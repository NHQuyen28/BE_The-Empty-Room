using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using TheEmptyRoom.CoreAPI.Controllers;
using TheEmptyRoom.CoreAPI.DTOs.Requests;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;
using TheEmptyRoom.Infrastructure.Services;
using TheEmptyRoom.Infrastructure.Ultilities;
using Xunit;

namespace TheEmptyRoom.Tests;

/// <summary>
/// Security & Architecture Regression Tests covering all 13 Audit Items (C1, C2, H1, H3, ResetPassword, RateLimiting, SSO, Legacy, M2).
/// </summary>
public class AuthSecurityAuditTests
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    private static HttpRequestMessage Authorized(HttpMethod method, string url, string token, object? body = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body != null) req.Content = JsonContent.Create(body);
        return req;
    }

    private static async Task<string> LoginAndGetTokenAsync(HttpClient client, string username, string password, string platform = "web")
    {
        var res = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            UsernameOrEmail = username,
            Password = password,
            Platform = platform
        });
        res.EnsureSuccessStatusCode();
        var body = await res.Content.ReadFromJsonAsync<ApiResponse<AuthResponse>>(JsonOpts);
        return body!.Data!.Token;
    }

    // [C1] EmailSender must fail clearly when unconfigured (no hardcoded Gmail/AppPassword fallback)
    [Fact]
    public async Task C1_EmailSender_WhenUnconfigured_ThrowsWithoutHardcodedFallback()
    {
        var httpClientFactory = new Mock<IHttpClientFactory>();
        var emailSettings = Options.Create(new EmailSettings());
        var emptyConfig = new ConfigurationBuilder().Build();
        var sender = new EmailSender(httpClientFactory.Object, emailSettings, emptyConfig, NullLogger<EmailSender>.Instance);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sender.SendEmailAsync("player@test.com", "Subject", "<p>Body</p>"));

        Assert.Contains("GoogleScriptUrl", ex.Message);
    }

    // [C1 / Items 8, 9, 10] Production logging must NEVER include plaintext OTP codes
    [Fact]
    public async Task C1_AuthService_InProduction_NeverLogsPlaintextOtpWhenEmailFails()
    {
        var userRepo = new Mock<IUserRepository>();
        var otpRepo = new Mock<IOtpTokenRepository>();
        var jwt = new JwtTokenGenerator(Options.Create(new JwtSettings
        {
            SecretKey = "SecurityAuditSecretKey_MustBeAtLeast32BytesLong123!",
            Issuer = "TestIssuer",
            Audience = "TestAudience",
            ExpiryInDays = 7
        }));
        var authOptions = Options.Create(new AuthOptions());
        var emailSender = new Mock<EmailSender>(
            new Mock<IHttpClientFactory>().Object,
            Options.Create(new EmailSettings()),
            new ConfigurationBuilder().Build(),
            NullLogger<EmailSender>.Instance);
        emailSender.Setup(e => e.SendEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ThrowsAsync(new InvalidOperationException("Email provider unreachable"));

        var capturedLogs = new List<string>();
        var loggerMock = new Mock<ILogger<AuthService>>();
        loggerMock.Setup(l => l.Log(
            It.IsAny<LogLevel>(),
            It.IsAny<EventId>(),
            It.IsAny<It.IsAnyType>(),
            It.IsAny<Exception?>(),
            It.IsAny<Func<It.IsAnyType, Exception?, string>>()))
            .Callback<LogLevel, EventId, object, Exception?, Delegate>((_, _, state, _, _) =>
            {
                capturedLogs.Add(state.ToString() ?? string.Empty);
            });

        var prodEnv = new Mock<IHostEnvironment>();
        prodEnv.Setup(e => e.EnvironmentName).Returns(Environments.Production);

        var user = new User { Id = "u_log", Username = "log_user", Email = "log@ter.com", IsEmailVerified = true, Status = "ACTIVE" };
        string? issuedOtp = null;
        userRepo.Setup(r => r.GetByEmailAsync("log@ter.com")).ReturnsAsync(user);
        otpRepo.Setup(r => r.UpsertAsync(It.IsAny<OtpToken>()))
            .Callback<OtpToken>(t => issuedOtp = t.Code)
            .Returns(Task.CompletedTask);

        var otpService = new OtpService(otpRepo.Object, authOptions);
        var sessionService = new SessionService(userRepo.Object, jwt, authOptions, NullLogger<SessionService>.Instance);
        var authService = new AuthService(userRepo.Object, otpService, sessionService, jwt, emailSender.Object, loggerMock.Object, prodEnv.Object);

        await authService.GenerateAndSendOtpAsync("log@ter.com");

        Assert.False(string.IsNullOrWhiteSpace(issuedOtp));
        Assert.NotEmpty(capturedLogs);
        Assert.All(capturedLogs, msg => Assert.DoesNotContain(issuedOtp!, msg));
    }

    // [H1 - Items 3 & 4] Expired temporary ban automatically unbans on BOTH Login and SSO Exchange
    [Fact]
    public async Task H1_ExpiredTemporaryBan_AutoUnbansOnLoginAndSsoExchange()
    {
        using var factory = new WebPlatformTestFactory();
        var expiredBan = new UserBanInfo
        {
            Reason = "Expired temp ban",
            Duration = "1d",
            DurationText = "1 Ngày",
            BannedAt = DateTime.UtcNow.AddDays(-2),
            BannedUntil = DateTime.UtcNow.AddMinutes(-5)
        };

        var userLogin = factory.SeedUser("exp_login", "exp_login@ter.com", "Password123!", status: "BANNED", banInfo: expiredBan);
        var client = factory.CreateClient();

        // 1. Login auto-unbans and returns 200 OK
        var loginRes = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            UsernameOrEmail = "exp_login",
            Password = "Password123!",
            Platform = "web"
        });
        Assert.Equal(HttpStatusCode.OK, loginRes.StatusCode);
        var updatedLoginUser = await factory.Users.GetByIdAsync(userLogin.Id!);
        Assert.Equal("ACTIVE", updatedLoginUser!.Status);
        Assert.Null(updatedLoginUser.BanInfo);

        // 2. SSO Exchange also auto-unbans when BanInfo.BannedUntil has elapsed
        var userSso = factory.SeedUser("exp_sso", "exp_sso@ter.com", "Password123!", status: "BANNED", banInfo: expiredBan);
        await factory.SsoCodes.CreateAsync(new SsoCode
        {
            Code = "valid-sso-expired-ban-code",
            UserId = userSso.Id!,
            CreatedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddSeconds(60)
        });

        var ssoRes = await client.PostAsJsonAsync("/api/auth/sso-exchange", new SsoExchangeRequest { Code = "valid-sso-expired-ban-code" });
        Assert.Equal(HttpStatusCode.OK, ssoRes.StatusCode);
        var updatedSsoUser = await factory.Users.GetByIdAsync(userSso.Id!);
        Assert.Equal("ACTIVE", updatedSsoUser!.Status);
        Assert.Null(updatedSsoUser.BanInfo);
    }

    // [H3 - Items 5 & 6] Logout and Heartbeat ignore body platform override (strictly use JWT claim)
    [Fact]
    public async Task H3_LogoutAndHeartbeat_IgnoreBodyPlatformOverride_UseSignedJwtClaimOnly()
    {
        using var factory = new WebPlatformTestFactory();
        var user = factory.SeedUser("iso_user", "iso@ter.com", "Password123!");
        var client = factory.CreateClient();

        var webToken = await LoginAndGetTokenAsync(client, "iso_user", "Password123!", "web");
        var gameToken = await LoginAndGetTokenAsync(client, "iso_user", "Password123!", "game");

        // Send a web JWT to /logout while attempting to spoof body platform = "game"
        var logoutRes = await client.SendAsync(Authorized(
            HttpMethod.Post,
            "/api/auth/logout",
            webToken,
            new LogoutRequest { Platform = "game" }));
        Assert.Equal(HttpStatusCode.OK, logoutRes.StatusCode);

        // Web session must be logged out, while Game session MUST remain active
        var stored = await factory.Users.GetByIdAsync(user.Id!);
        Assert.False(stored!.IsWebOnline);
        Assert.True(stored.IsGameOnline);

        // Game JWT heartbeat with spoofed body platform = "web" must still succeed for game
        var gameHb = await client.SendAsync(Authorized(
            HttpMethod.Post,
            "/api/auth/heartbeat",
            gameToken,
            new LogoutRequest { Platform = "web" }));
        Assert.Equal(HttpStatusCode.OK, gameHb.StatusCode);

        // Revoked Web JWT heartbeat must return 401
        var webHb = await client.SendAsync(Authorized(HttpMethod.Post, "/api/auth/heartbeat", webToken));
        Assert.Equal(HttpStatusCode.Unauthorized, webHb.StatusCode);
    }

    // [H1/H3 - Item 6] Admin banning an online user immediately invalidates their existing JWT
    [Fact]
    public async Task H1_H3_AdminBan_ImmediatelyRevokesActiveSessionAndRejectsExistingJwt()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("admin_kick", "ak@ter.com", "AdminPass123!", role: "admin");
        var target = factory.SeedUser("online_cheater", "cheat@ter.com", "Password123!");
        var client = factory.CreateClient();

        var adminToken = await LoginAndGetTokenAsync(client, "admin_kick", "AdminPass123!", "web");
        var targetToken = await LoginAndGetTokenAsync(client, "online_cheater", "Password123!", "game");

        // Confirm target JWT works before ban
        var beforeBan = await client.SendAsync(Authorized(HttpMethod.Get, "/api/user/profile", targetToken));
        Assert.Equal(HttpStatusCode.OK, beforeBan.StatusCode);

        // Admin bans target
        var banRes = await client.SendAsync(Authorized(
            HttpMethod.Post,
            $"/api/admin/users/{target.Id}/ban",
            adminToken,
            new BanUserRequest { Reason = "Speed hack", Duration = "7d" }));
        Assert.Equal(HttpStatusCode.OK, banRes.StatusCode);

        // Existing target JWT must be rejected immediately with 401 on OnTokenValidated
        var afterBanProfile = await client.SendAsync(Authorized(HttpMethod.Get, "/api/user/profile", targetToken));
        Assert.Equal(HttpStatusCode.Unauthorized, afterBanProfile.StatusCode);

        var afterBanHb = await client.SendAsync(Authorized(HttpMethod.Post, "/api/auth/heartbeat", targetToken));
        Assert.Equal(HttpStatusCode.Unauthorized, afterBanHb.StatusCode);
    }

    // [Item 7] ResetPassword fallback OTPCode enforces MaxOtpAttempts AND revokes all Web/Game sessions
    [Fact]
    public async Task Item7_ResetPasswordFallbackOtp_EnforcesMaxAttemptsAndRevokesAllSessions()
    {
        using var factory = new WebPlatformTestFactory();
        var user = factory.SeedUser("rst_user", "rst@ter.com", "OldPassword123!");
        var client = factory.CreateClient();

        // Login on both web and game
        var webToken = await LoginAndGetTokenAsync(client, "rst_user", "OldPassword123!", "web");
        var gameToken = await LoginAndGetTokenAsync(client, "rst_user", "OldPassword123!", "game");

        // Seed a ResetPassword OTP
        await factory.OtpTokens.UpsertAsync(new OtpToken
        {
            UserId = user.Id!,
            Purpose = OtpPurpose.ResetPassword,
            Code = "654321",
            Attempts = 0,
            LastSentAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddMinutes(10)
        });

        // 5 failed attempts with wrong OTPCode must lock & delete the OTP
        var otpRepo = factory.OtpTokens;
        for (int i = 0; i < 4; i++)
        {
            var status = await otpRepo.ValidateAndConsumeAtomicAsync(user.Id!, OtpPurpose.ResetPassword, "000000", DateTime.UtcNow, 5);
            Assert.Equal(OtpConsumeStatus.InvalidCode, status);
        }
        var fifthStatus = await otpRepo.ValidateAndConsumeAtomicAsync(user.Id!, OtpPurpose.ResetPassword, "000000", DateTime.UtcNow, 5);
        Assert.Equal(OtpConsumeStatus.LockedOut, fifthStatus);
        Assert.Null(await otpRepo.GetAsync(user.Id!, OtpPurpose.ResetPassword));

        // Seed fresh OTP and reset password via API
        await factory.OtpTokens.UpsertAsync(new OtpToken
        {
            UserId = user.Id!,
            Purpose = OtpPurpose.ResetPassword,
            Code = "777888",
            Attempts = 0,
            LastSentAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddMinutes(10)
        });

        var resetRes = await client.PostAsJsonAsync("/api/auth/reset-password", new ResetPasswordRequest
        {
            Email = "rst@ter.com",
            OTPCode = "777888",
            NewPassword = "BrandNewPassword123!"
        });
        Assert.Equal(HttpStatusCode.OK, resetRes.StatusCode);

        // Both previous Web and Game JWTs must now be revoked (401)
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Authorized(HttpMethod.Get, "/api/user/profile", webToken))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Authorized(HttpMethod.Get, "/api/user/profile", gameToken))).StatusCode);
    }

    // [Items 9 & 10] Resend endpoints have otp-limiter attribute and enforce 429
    [Fact]
    public async Task Items9And10_ResendOtpEndpoints_HaveOtpRateLimiterAndReturn429()
    {
        var verifyAttr = typeof(AuthController)
            .GetMethod(nameof(AuthController.ResendVerificationOtp))!
            .GetCustomAttribute<EnableRateLimitingAttribute>();
        var forgotAttr = typeof(AuthController)
            .GetMethod(nameof(AuthController.ResendForgotPasswordOtp))!
            .GetCustomAttribute<EnableRateLimitingAttribute>();

        Assert.NotNull(verifyAttr);
        Assert.Equal("otp-limiter", verifyAttr!.PolicyName);
        Assert.NotNull(forgotAttr);
        Assert.Equal("otp-limiter", forgotAttr!.PolicyName);

        using var factory = new WebPlatformTestFactory();
        var client = factory.CreateClient();

        // Trigger 6 rapid requests to resend-verification-otp -> 6th returns 429
        HttpStatusCode lastCode = HttpStatusCode.OK;
        for (int i = 0; i < 6; i++)
        {
            var res = await client.PostAsJsonAsync("/api/auth/resend-verification-otp", new ForgotPasswordRequest { Email = $"unknown{i}@ter.com" });
            lastCode = res.StatusCode;
        }
        Assert.Equal(HttpStatusCode.TooManyRequests, lastCode);
    }

    // [Item 12] Legacy /api/auth/verify-email is removed (404) and /api/auth/verify-otp activates atomically
    [Fact]
    public async Task Item12_LegacyVerifyEmail_IsRemoved_AndVerifyOtpActivatesAtomically()
    {
        using var factory = new WebPlatformTestFactory();
        var pending = factory.SeedUser("legacy_u", "legacy@ter.com", "Password123!", status: "PENDING", verified: false);
        await factory.OtpTokens.UpsertAsync(new OtpToken
        {
            UserId = pending.Id!,
            Purpose = OtpPurpose.EmailVerification,
            Code = "246810",
            ExpiresAt = DateTime.UtcNow.AddMinutes(5)
        });

        var client = factory.CreateClient();
        var legacyRes = await client.PostAsJsonAsync("/api/auth/verify-email", new VerifyOtpRequest
        {
            Email = "legacy@ter.com",
            OTPCode = "246810"
        });
        Assert.Equal(HttpStatusCode.NotFound, legacyRes.StatusCode);

        var otpRes = await client.PostAsJsonAsync("/api/auth/verify-otp", new VerifyOtpRequest
        {
            Email = "legacy@ter.com",
            OTPCode = "246810",
            Purpose = "register",
            Platform = "web"
        });
        Assert.Equal(HttpStatusCode.OK, otpRes.StatusCode);

        var stored = await factory.Users.GetByIdAsync(pending.Id!);
        Assert.True(stored!.IsEmailVerified);
        Assert.Equal("ACTIVE", stored.Status);
    }

    // [Item 13 / M2] Standardized ErrorCode + Backward-Compatible JSON fields for Unity/Web
    [Fact]
    public async Task Item13_AuthErrorResponses_IncludeStandardErrorCodeAndLegacyFields()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("banned_json", "bj@ter.com", "Password123!", status: "BANNED", banInfo: new UserBanInfo
        {
            Reason = "Violation",
            Duration = "permanent",
            DurationText = "Vĩnh viễn",
            BannedUntil = null
        });
        factory.SeedUser("unver_json", "uj@ter.com", "Password123!", status: "PENDING", verified: false);
        factory.SeedUser("dup_json", "dj@ter.com", "Password123!");
        var client = factory.CreateClient();

        // 1. AUTH_BANNED keeps banInfo + errorCode
        var banRes = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest { UsernameOrEmail = "banned_json", Password = "Password123!" });
        Assert.Equal(HttpStatusCode.Forbidden, banRes.StatusCode);
        using (var doc = JsonDocument.Parse(await banRes.Content.ReadAsStringAsync()))
        {
            Assert.False(doc.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal(AuthErrorCodes.AuthBanned, doc.RootElement.GetProperty("errorCode").GetString());
            Assert.True(doc.RootElement.TryGetProperty("banInfo", out _));
            Assert.True(doc.RootElement.TryGetProperty("errors", out _));
        }

        // 2. AUTH_UNVERIFIED keeps requiresVerification, email, username + errorCode
        var unverRes = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest { UsernameOrEmail = "unver_json", Password = "Password123!" });
        Assert.Equal(HttpStatusCode.Forbidden, unverRes.StatusCode);
        using (var doc = JsonDocument.Parse(await unverRes.Content.ReadAsStringAsync()))
        {
            Assert.False(doc.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal(AuthErrorCodes.AuthUnverified, doc.RootElement.GetProperty("errorCode").GetString());
            Assert.True(doc.RootElement.GetProperty("requiresVerification").GetBoolean());
            Assert.Equal("uj@ter.com", doc.RootElement.GetProperty("email").GetString());
        }

        // 3. ALREADY_ONLINE keeps platform + errorCode
        _ = await LoginAndGetTokenAsync(client, "dup_json", "Password123!", "web");
        var dupRes = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest { UsernameOrEmail = "dup_json", Password = "Password123!", Platform = "web" });
        Assert.Equal(HttpStatusCode.Conflict, dupRes.StatusCode);
        using (var doc = JsonDocument.Parse(await dupRes.Content.ReadAsStringAsync()))
        {
            Assert.False(doc.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal(AuthErrorCodes.AlreadyOnline, doc.RootElement.GetProperty("errorCode").GetString());
            Assert.Equal("web", doc.RootElement.GetProperty("platform").GetString());
        }
    }
}

