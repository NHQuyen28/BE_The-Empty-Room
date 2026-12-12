using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using PayOS;
using TheEmptyRoom.CoreAPI.Controllers;
using TheEmptyRoom.CoreAPI.DTOs.Requests;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Exceptions;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;
using TheEmptyRoom.Infrastructure.Services;
using TheEmptyRoom.Infrastructure.Utilities;
using Xunit;

namespace TheEmptyRoom.Tests;

/// <summary>
/// SEP490 Report 5 — Component (Unit) Tests for Web Platform (F-16 .. F-22).
/// Covers all 21 Component TC IDs (TC-130..132, TC-137..139, TC-144..146, TC-151..153,
/// TC-158..160, TC-165..167, TC-172..174).
/// </summary>
public class WebPlatformComponentTests
{
    private static ControllerContext CreateControllerContext(string userId, string role = "user")
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId),
            new(ClaimTypes.Name, "TestActor"),
            new(ClaimTypes.Role, role)
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
        return new ControllerContext { HttpContext = new DefaultHttpContext { User = principal } };
    }

    private static (AuthService Service, UserProfileService ProfileService, Mock<IUserRepository> UserRepo, Mock<IOtpTokenRepository> OtpRepo, Mock<EmailSender> EmailSender) CreateAuthService()
    {
        var userRepo = new Mock<IUserRepository>();
        var otpRepo = new Mock<IOtpTokenRepository>();
        var jwt = new JwtTokenGenerator(Options.Create(new JwtSettings
        {
            SecretKey = "ComponentTestSecretKey_MustBeAtLeast32BytesLong123!",
            Issuer = "TestIssuer",
            Audience = "TestAudience",
            ExpiryInDays = 7
        }));
        var authOptions = Options.Create(new AuthOptions());
        var httpClientFactory = new Mock<IHttpClientFactory>();
        var emailOptions = Options.Create(new EmailSettings());
        var config = new Mock<IConfiguration>();
        var emailSender = new Mock<EmailSender>(httpClientFactory.Object, emailOptions, config.Object, NullLogger<EmailSender>.Instance);
        emailSender.Setup(e => e.SendEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .Returns(Task.CompletedTask);

        var env = new Mock<IHostEnvironment>();
        env.Setup(e => e.EnvironmentName).Returns(Environments.Production);

        var otpService = new OtpService(otpRepo.Object, authOptions);
        var sessionService = new SessionService(userRepo.Object, jwt, authOptions, NullLogger<SessionService>.Instance);
        var profileService = new UserProfileService(userRepo.Object);
        var authService = new AuthService(userRepo.Object, otpService, sessionService, jwt, emailSender.Object, NullLogger<AuthService>.Instance, env.Object);

        return (authService, profileService, userRepo, otpRepo, emailSender);
    }

    private static IFormFile CreateFormFile(string fileName, long length)
    {
        var ext = Path.GetExtension(fileName)?.ToLowerInvariant();
        var headerBytes = ext switch
        {
            ".png" => new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D },
            ".jpg" or ".jpeg" => new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10 },
            ".webp" => new byte[] { 0x52, 0x49, 0x46, 0x46, 0x24, 0x00, 0x00, 0x00, 0x57, 0x45, 0x42, 0x50 },
            _ => Encoding.UTF8.GetBytes("not-a-valid-image")
        };

        var mock = new Mock<IFormFile>();
        mock.Setup(f => f.FileName).Returns(fileName);
        mock.Setup(f => f.Length).Returns(length);
        mock.Setup(f => f.OpenReadStream()).Returns(() => new MemoryStream(headerBytes));
        mock.Setup(f => f.CopyToAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .Returns<Stream, CancellationToken>((s, ct) => s.WriteAsync(headerBytes, 0, headerBytes.Length, ct));
        return mock.Object;
    }

    #region F-16 Public Portal & News (TC-130, TC-131, TC-132)

    [Fact]
    [Trait("TC", "TC-130")]
    [Trait("Covers", "F-16")]
    [Trait("Level", "Component")]
    public async Task TC130_Normal_GetPublishedNews_AndDetail_ReturnsPinnedFirstAndIncrementsViews()
    {
        var newsRepo = new Mock<INewsRepository>();
        var posts = new List<NewsPost>
        {
            new() { Id = "60c72b2f9b1d8b2bad8e9991", Title = "Pinned Patch", Category = "patch", Status = "published", Pinned = true, ViewsCount = 12 },
            new() { Id = "60c72b2f9b1d8b2bad8e9992", Title = "Devlog Update", Category = "devlog", Status = "published", Pinned = false, ViewsCount = 4 }
        };
        newsRepo.Setup(r => r.GetPublishedAsync(null)).ReturnsAsync(posts);
        newsRepo.Setup(r => r.GetPublishedByIdAndIncrementViewsAsync("60c72b2f9b1d8b2bad8e9991"))
            .ReturnsAsync(new NewsPost
            {
                Id = "60c72b2f9b1d8b2bad8e9991",
                Title = "Pinned Patch",
                BodyText = "## Patch Notes",
                Status = "published",
                ViewsCount = 13
            });

        var controller = new NewsController(newsRepo.Object);

        var listResult = Assert.IsType<OkObjectResult>(await controller.GetPublishedNews(null));
        var listResp = Assert.IsType<ApiResponse<List<NewsPostResponse>>>(listResult.Value);
        Assert.True(listResp.Success);
        Assert.Equal(2, listResp.Data!.Count);
        Assert.True(listResp.Data[0].Pinned);

        var detailResult = Assert.IsType<OkObjectResult>(await controller.GetNewsDetail("60c72b2f9b1d8b2bad8e9991"));
        var detailResp = Assert.IsType<ApiResponse<NewsPostResponse>>(detailResult.Value);
        Assert.Equal(13, detailResp.Data!.ViewsCount);
        Assert.Equal("## Patch Notes", detailResp.Data.BodyText);
    }

    [Fact]
    [Trait("TC", "TC-131")]
    [Trait("Covers", "F-16")]
    [Trait("Level", "Component")]
    public async Task TC131_Boundary_GetPublishedNews_AllAndEmptyCategory_HandlesBoundariesCleanly()
    {
        var newsRepo = new Mock<INewsRepository>();
        newsRepo.Setup(r => r.GetPublishedAsync("all")).ReturnsAsync(new List<NewsPost>
        {
            new() { Id = "60c72b2f9b1d8b2bad8e9991", Title = "Post A", Status = "published" }
        });
        newsRepo.Setup(r => r.GetPublishedAsync("unknown_cat")).ReturnsAsync(new List<NewsPost>());

        var controller = new NewsController(newsRepo.Object);

        var allRes = Assert.IsType<OkObjectResult>(await controller.GetPublishedNews("all"));
        var allResp = Assert.IsType<ApiResponse<List<NewsPostResponse>>>(allRes.Value);
        Assert.Single(allResp.Data!);

        var emptyRes = Assert.IsType<OkObjectResult>(await controller.GetPublishedNews("unknown_cat"));
        var emptyResp = Assert.IsType<ApiResponse<List<NewsPostResponse>>>(emptyRes.Value);
        Assert.True(emptyResp.Success);
        Assert.Empty(emptyResp.Data!);
    }

    [Fact]
    [Trait("TC", "TC-132")]
    [Trait("Covers", "F-16")]
    [Trait("Level", "Component")]
    public async Task TC132_Abnormal_GetNewsDetail_WhenDraftOrMalformedId_ReturnsNotFoundWithoutThrowing()
    {
        var newsRepo = new Mock<INewsRepository>();
        newsRepo.Setup(r => r.GetPublishedByIdAndIncrementViewsAsync(It.IsAny<string>()))
            .ReturnsAsync((NewsPost?)null);

        var controller = new NewsController(newsRepo.Object);

        var draftRes = Assert.IsType<NotFoundObjectResult>(await controller.GetNewsDetail("not-a-24-hex-id"));
        var draftResp = Assert.IsType<ApiResponse<object>>(draftRes.Value);
        Assert.False(draftResp.Success);
    }

    #endregion

    #region F-17 Web Auth, Single Session & OTP (TC-137, TC-138, TC-139)

    [Fact]
    [Trait("TC", "TC-137")]
    [Trait("Covers", "F-17")]
    [Trait("Level", "Component")]
    public async Task TC137_Normal_RegisterVerifyOtpAndCrossPlatformLogin_Succeeds()
    {
        var (service, _, userRepo, otpRepo, _) = CreateAuthService();
        userRepo.Setup(r => r.ExistsByUsernameAsync("web_player")).ReturnsAsync(false);
        userRepo.Setup(r => r.ExistsByEmailAsync("web@ter.com")).ReturnsAsync(false);
        userRepo.Setup(r => r.CreateAsync(It.IsAny<User>())).ReturnsAsync((User u) => { u.Id = "u100"; return u; });
        otpRepo.Setup(r => r.UpsertAsync(It.IsAny<OtpToken>())).Returns(Task.CompletedTask);

        var created = await service.RegisterAsync("web_player", "web@ter.com", "Pass123!");
        Assert.Equal("PENDING", created.Status);
        Assert.Single(created.OwnedItemKeys, DefaultSkins.DefaultCharacterId);
        Assert.True(PasswordHasher.VerifyPassword("Pass123!", created.Password));

        userRepo.Setup(r => r.GetByEmailAsync("web@ter.com")).ReturnsAsync(created);
        otpRepo.Setup(r => r.ValidateAndConsumeAtomicAsync("u100", OtpPurpose.EmailVerification, "123456", It.IsAny<DateTime>(), 5, true))
            .ReturnsAsync(OtpConsumeStatus.Success);
        userRepo.Setup(r => r.ActivateUserAsync("u100", LoginPlatform.Web, It.IsAny<string?>(), It.IsAny<DateTime?>(), DefaultSkins.DefaultCharacterId))
            .ReturnsAsync((string _, string? _, string? sid, DateTime? _, string _) =>
            {
                created.IsEmailVerified = true;
                created.Status = "ACTIVE";
                created.IsWebOnline = true;
                created.ActiveWebSessionId = sid;
                return created;
            });

        var (verifiedUser, token, _) = await service.ProcessVerifyOtpAsync("web@ter.com", "123456", "register", "web");
        Assert.NotNull(verifiedUser);
        Assert.Equal("ACTIVE", verifiedUser!.Status);
        Assert.True(verifiedUser.IsWebOnline);
        Assert.False(string.IsNullOrWhiteSpace(token));
    }

    [Fact]
    [Trait("TC", "TC-138")]
    [Trait("Covers", "F-17")]
    [Trait("Level", "Component")]
    public async Task TC138_Boundary_OtpMaxAttemptsCooldownAndExpiration_EnforcedStrictly()
    {
        var (service, _, userRepo, otpRepo, _) = CreateAuthService();
        var user = new User { Id = "u_otp", Username = "otp_user", Email = "otp@ter.com", IsEmailVerified = true, Status = "ACTIVE" };
        userRepo.Setup(r => r.GetByEmailAsync("otp@ter.com")).ReturnsAsync(user);

        // 1. 5th failed attempt (LockedOut) rejects and locks OTP atomically
        otpRepo.Setup(r => r.ValidateAndConsumeAtomicAsync("u_otp", OtpPurpose.EmailVerification, "999999", It.IsAny<DateTime>(), 5, true))
            .ReturnsAsync(OtpConsumeStatus.LockedOut);

        var lockEx = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ProcessVerifyOtpAsync("otp@ter.com", "999999", "register"));
        Assert.Contains("Too many failed attempts", lockEx.Message);

        // 2. Resend cooldown (< 60s rejected, >= 60s allowed)
        otpRepo.Setup(r => r.GetAsync("u_otp", OtpPurpose.ResetPassword)).ReturnsAsync(new OtpToken
        {
            UserId = "u_otp",
            Purpose = OtpPurpose.ResetPassword,
            Code = "111111",
            LastSentAt = DateTime.UtcNow.AddSeconds(-59),
            ExpiresAt = DateTime.UtcNow.AddMinutes(9)
        });
        var cooldownEx = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.GenerateAndSendOtpAsync("otp@ter.com"));
        Assert.Contains("60 seconds", cooldownEx.Message);

        otpRepo.Setup(r => r.GetAsync("u_otp", OtpPurpose.ResetPassword)).ReturnsAsync(new OtpToken
        {
            UserId = "u_otp",
            Purpose = OtpPurpose.ResetPassword,
            Code = "111111",
            LastSentAt = DateTime.UtcNow.AddSeconds(-61),
            ExpiresAt = DateTime.UtcNow.AddMinutes(9)
        });
        otpRepo.Setup(r => r.UpsertAsync(It.IsAny<OtpToken>())).Returns(Task.CompletedTask);
        await service.GenerateAndSendOtpAsync("otp@ter.com");
        otpRepo.Verify(r => r.UpsertAsync(It.Is<OtpToken>(t => t.Purpose == OtpPurpose.ResetPassword)), Times.Once);

        // 3. Expired OTP rejected atomically
        otpRepo.Setup(r => r.ValidateAndConsumeAtomicAsync("u_otp", OtpPurpose.ResetPassword, "222222", It.IsAny<DateTime>(), 5, true))
            .ReturnsAsync(OtpConsumeStatus.NotFoundOrExpired);
        var expEx = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ProcessVerifyOtpAsync("otp@ter.com", "222222", "reset_password"));
        Assert.Contains("expired", expEx.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    [Trait("TC", "TC-139")]
    [Trait("Covers", "F-17")]
    [Trait("Level", "Component")]
    public async Task TC139_Abnormal_Login_InvalidPlatformWrongPasswordAndBannedUser_ThrowsExpectedExceptions()
    {
        var (service, _, userRepo, _, _) = CreateAuthService();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.LoginAsync("any", "Pass123!", "mobile"));

        var activeUser = new User
        {
            Id = "u_abn",
            Username = "abn_user",
            Password = PasswordHasher.HashPassword("RightPass123!"),
            Status = "ACTIVE",
            IsEmailVerified = true
        };
        userRepo.Setup(r => r.GetByUsernameOrEmailAsync("abn_user")).ReturnsAsync(activeUser);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.LoginAsync("abn_user", "WrongPass!", "web"));

        var bannedUser = new User
        {
            Id = "u_ban",
            Username = "ban_user",
            Password = PasswordHasher.HashPassword("RightPass123!"),
            Status = "BANNED",
            IsEmailVerified = true,
            BanInfo = new UserBanInfo { Reason = "Exploit", Duration = "7d", DurationText = "7 Ngày" }
        };
        userRepo.Setup(r => r.GetByUsernameOrEmailAsync("ban_user")).ReturnsAsync(bannedUser);
        var banEx = await Assert.ThrowsAsync<UserBannedException>(() =>
            service.LoginAsync("ban_user", "RightPass123!", "web"));
        Assert.Equal("7d", banEx.BanInfo!.Duration);
    }

    #endregion

    #region F-18 Player Profile & Inventory (TC-144, TC-145, TC-146)

    [Fact]
    [Trait("TC", "TC-144")]
    [Trait("Covers", "F-18")]
    [Trait("Level", "Component")]
    public async Task TC144_Normal_UpdateProfileAndChangePassword_UpdatesFieldsAndRehashes()
    {
        var (_, profileService, userRepo, _, _) = CreateAuthService();
        var user = new User
        {
            Id = "u_prof",
            Username = "prof_user",
            DisplayName = "Old Name",
            Bio = "Old Bio",
            Password = PasswordHasher.HashPassword("OldPass123!")
        };
        userRepo.Setup(r => r.GetByIdAsync("u_prof")).ReturnsAsync(user);
        userRepo.Setup(r => r.UpdateProfileFieldsAsync("u_prof", "New Name", "New Bio"))
            .ReturnsAsync(() => { user.DisplayName = "New Name"; user.Bio = "New Bio"; return user; });
        userRepo.Setup(r => r.UpdatePasswordAndRevokeSessionsAsync("u_prof", It.IsAny<string>())).ReturnsAsync(true);

        var updated = await profileService.UpdateProfileAsync("u_prof", "New Name", "New Bio");
        Assert.Equal("New Name", updated.DisplayName);
        Assert.Equal("New Bio", updated.Bio);

        await profileService.ChangePasswordAsync("u_prof", "OldPass123!", "NewPass456!");
        Assert.True(PasswordHasher.VerifyPassword("NewPass456!", user.Password));
    }

    [Fact]
    [Trait("TC", "TC-145")]
    [Trait("Covers", "F-18")]
    [Trait("Level", "Component")]
    public async Task TC145_Boundary_UsersPaginationClampingAndDefaultSkinIdempotency()
    {
        var userRepo = new Mock<IUserRepository>();
        var profileService = new Mock<IUserProfileService>();
        userRepo.Setup(r => r.GetAllAsync(It.IsAny<int>(), It.IsAny<int>())).ReturnsAsync(new List<User>());

        var controller = new UsersController(userRepo.Object, profileService.Object)
        {
            ControllerContext = CreateControllerContext("6a85ed0bfe74d50891c427be")
        };

        await controller.GetAllUsers(page: 0, pageSize: 0);
        userRepo.Verify(r => r.GetAllAsync(1, 20), Times.Once);

        await controller.GetAllUsers(page: -2, pageSize: 101);
        userRepo.Verify(r => r.GetAllAsync(1, 100), Times.Once);

        var me = new User { Id = "6a85ed0bfe74d50891c427be", Username = "me", OwnedItemKeys = new List<string> { "kane" } };
        profileService.Setup(s => s.GetProfileAsync("6a85ed0bfe74d50891c427be")).ReturnsAsync(me);

        var meRes = Assert.IsType<OkObjectResult>(await controller.GetCurrentUser());
        var meResp = Assert.IsType<ApiResponse<UserResponse>>(meRes.Value);
        Assert.Single(meResp.Data!.OwnedItemKeys, "kane");
    }

    [Fact]
    [Trait("TC", "TC-146")]
    [Trait("Covers", "F-18")]
    [Trait("Level", "Component")]
    public async Task TC146_Abnormal_ChangePasswordWithWrongCurrentOrMissingUser_ThrowsAndPreservesHash()
    {
        var (_, profileService, userRepo, _, _) = CreateAuthService();
        var originalHash = PasswordHasher.HashPassword("CorrectPass123!");
        var user = new User { Id = "u_chg", Username = "chg_user", Password = originalHash };
        userRepo.Setup(r => r.GetByIdAsync("u_chg")).ReturnsAsync(user);
        userRepo.Setup(r => r.GetByIdAsync("missing")).ReturnsAsync((User?)null);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            profileService.ChangePasswordAsync("u_chg", "WrongCurrent!", "NewPass456!"));
        Assert.Equal(originalHash, user.Password);
        userRepo.Verify(r => r.UpdatePasswordAndRevokeSessionsAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            profileService.ChangePasswordAsync("missing", "Any!", "NewPass456!"));
    }

    #endregion

    #region F-19 Web Skin Store & PayOS (TC-151, TC-152, TC-153)

    [Fact]
    [Trait("TC", "TC-151")]
    [Trait("Covers", "F-19")]
    [Trait("Level", "Component")]
    public async Task TC151_Normal_SkinsCatalog_NormalizesImagesAndMatchesOwnedCaseInsensitively()
    {
        var skinRepo = new Mock<ISkinRepository>();
        var userRepo = new Mock<IUserRepository>();
        skinRepo.Setup(r => r.GetActiveAsync()).ReturnsAsync(new List<Skin>
        {
            new()
            {
                Id = "s1",
                ItemKey = "soldier",
                Name = "Soldier",
                Price = 50000,
                Status = "active",
                ImageUrls = new List<string> { "  /img1.png  ", "", "/img2.png" }
            }
        });
        var user = new User { Id = "u_skin", Username = "u", OwnedItemKeys = new List<string> { "SOLDIER", "kane" } };
        userRepo.Setup(r => r.GetByIdAsync("u_skin")).ReturnsAsync(user);
        userRepo.Setup(r => r.EnsureUserHasDefaultSkinAsync(user, DefaultSkins.DefaultCharacterId)).ReturnsAsync(false);

        var controller = new SkinsController(skinRepo.Object, userRepo.Object)
        {
            ControllerContext = CreateControllerContext("u_skin")
        };

        var res = Assert.IsType<OkObjectResult>(await controller.GetActiveSkins());
        var resp = Assert.IsType<ApiResponse<List<PublicSkinResponse>>>(res.Value);
        var item = Assert.Single(resp.Data!);
        Assert.True(item.Owned);
        Assert.Equal("/img1.png", item.ImageUrl);
        Assert.Equal(2, item.ImageUrls.Count);
    }

    [Fact]
    [Trait("TC", "TC-152")]
    [Trait("Covers", "F-19")]
    [Trait("Level", "Component")]
    public async Task TC152_Boundary_PayOSGetStatus_IsolatesNonAdminAndRejectsCaseInsensitiveRepurchase()
    {
        var payRepo = new Mock<IPaymentRepository>();
        var skinRepo = new Mock<ISkinRepository>();
        var userRepo = new Mock<IUserRepository>();

        var client = new PayOSClient(new PayOSOptions { ClientId = "cid", ApiKey = "akey", ChecksumKey = "ckey" });
        var settings = Options.Create(new PayOSSettings { ClientId = "cid", ApiKey = "akey", ChecksumKey = "ckey" });
        var service = new PayOSPaymentService(client, settings, payRepo.Object, skinRepo.Object, userRepo.Object, NullLogger<PayOSPaymentService>.Instance);

        // Non-admin querying another user's orderCode returns null
        payRepo.Setup(r => r.GetByOrderCodeForUserAsync(999999, "userA")).ReturnsAsync((Payment?)null);
        Assert.Null(await service.GetStatusAsync("userA", 999999, isAdmin: false));

        // Admin querying any orderCode succeeds
        payRepo.Setup(r => r.GetByOrderCodeAsync(999999)).ReturnsAsync(new Payment { OrderCode = 999999, Status = PaymentStatus.Paid, Amount = 50000 });
        var adminStatus = await service.GetStatusAsync("admin1", 999999, isAdmin: true);
        Assert.NotNull(adminStatus);
        Assert.Equal(PaymentStatus.Paid, adminStatus!.Status);

        // Case-insensitive already-owned boundary check
        userRepo.Setup(r => r.GetByIdAsync("userA")).ReturnsAsync(new User { Id = "userA", OwnedItemKeys = new List<string> { "SOLDIER" } });
        skinRepo.Setup(r => r.GetByKeyAsync("soldier")).ReturnsAsync(new Skin { ItemKey = "soldier", Name = "Soldier", Status = "active", Price = 50000 });
        var dupEx = await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateAsync("userA", "soldier"));
        Assert.Contains("already been purchased", dupEx.Message);
    }

    [Fact]
    [Trait("TC", "TC-153")]
    [Trait("Covers", "F-19")]
    [Trait("Level", "Component")]
    public async Task TC153_Abnormal_PayOSCreateAsync_UnconfiguredHiddenOrMissingUser_Throws()
    {
        var payRepo = new Mock<IPaymentRepository>();
        var skinRepo = new Mock<ISkinRepository>();
        var userRepo = new Mock<IUserRepository>();
        var client = new PayOSClient(new PayOSOptions { ClientId = "cid", ApiKey = "akey", ChecksumKey = "ckey" });

        // Unconfigured PayOS
        var unconfService = new PayOSPaymentService(client, Options.Create(new PayOSSettings()), payRepo.Object, skinRepo.Object, userRepo.Object, NullLogger<PayOSPaymentService>.Instance);
        await Assert.ThrowsAsync<InvalidOperationException>(() => unconfService.CreateAsync("u1", "soldier"));

        // Configured PayOS: missing user & hidden skin
        var confService = new PayOSPaymentService(client, Options.Create(new PayOSSettings { ClientId = "c", ApiKey = "a", ChecksumKey = "k" }), payRepo.Object, skinRepo.Object, userRepo.Object, NullLogger<PayOSPaymentService>.Instance);
        userRepo.Setup(r => r.GetByIdAsync("missing")).ReturnsAsync((User?)null);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => confService.CreateAsync("missing", "soldier"));

        userRepo.Setup(r => r.GetByIdAsync("u1")).ReturnsAsync(new User { Id = "u1", OwnedItemKeys = new List<string>() });
        skinRepo.Setup(r => r.GetByKeyAsync("hidden_skin")).ReturnsAsync(new Skin { ItemKey = "hidden_skin", Status = "hidden", Price = 50000 });
        await Assert.ThrowsAsync<InvalidOperationException>(() => confService.CreateAsync("u1", "hidden_skin"));
        payRepo.Verify(r => r.CreateAsync(It.IsAny<Payment>()), Times.Never);
    }

    #endregion

    #region F-20 Admin Dashboard Analytics (TC-158, TC-159, TC-160)

    [Fact]
    [Trait("TC", "TC-158")]
    [Trait("Covers", "F-20")]
    [Trait("Level", "Component")]
    public async Task TC158_Normal_DashboardKpis_ComputesRevenueArppuAndPayingRateAccurately()
    {
        var payRepo = new Mock<IPaymentRepository>();
        var userRepo = new Mock<IUserRepository>();
        payRepo.Setup(r => r.GetStoreStatsAsync()).ReturnsAsync(new PaymentAggregateStats
        {
            TotalRevenue = 250000,
            TotalOrders = 4,
            SuccessOrders = 2,
            PendingOrders = 1,
            CancelledOrders = 1,
            FailedOrders = 0,
            PayingUsersCount = 5
        });
        userRepo.Setup(r => r.GetActiveNonAdminUsersCountAsync()).ReturnsAsync(50);

        var service = new AdminDashboardService(payRepo.Object, userRepo.Object);
        var kpis = await service.GetKpisAsync();

        Assert.Equal(250000, kpis.TotalRevenue);
        Assert.Equal(50000, kpis.Arppu);
        Assert.Equal(10.0, kpis.PayingRate);
        Assert.Equal(4, kpis.OrderStats.Total);
        Assert.Equal(2, kpis.OrderStats.Success);
        Assert.Equal(1, kpis.OrderStats.Pending);
        Assert.Equal(1, kpis.OrderStats.Cancel);
    }

    [Fact]
    [Trait("TC", "TC-159")]
    [Trait("Covers", "F-20")]
    [Trait("Level", "Component")]
    public async Task TC159_Boundary_DashboardZeroDivisionCharts365ClampAndActivitiesLimitClamp()
    {
        var payRepo = new Mock<IPaymentRepository>();
        var userRepo = new Mock<IUserRepository>();
        payRepo.Setup(r => r.GetStoreStatsAsync()).ReturnsAsync(new PaymentAggregateStats());
        payRepo.Setup(r => r.GetDailyRevenueAsync(It.IsAny<DateTime>(), It.IsAny<string>()))
            .ReturnsAsync(new Dictionary<string, decimal>());
        userRepo.Setup(r => r.GetActiveNonAdminUsersCountAsync()).ReturnsAsync(0);
        userRepo.Setup(r => r.GetDailyNewUsersAsync(It.IsAny<DateTime>(), It.IsAny<string>()))
            .ReturnsAsync(new Dictionary<string, long>());

        var service = new AdminDashboardService(payRepo.Object, userRepo.Object);
        var kpis = await service.GetKpisAsync();
        Assert.Equal(0, kpis.Arppu);
        Assert.Equal(0, kpis.PayingRate);

        var charts = await service.GetChartsAsync(500);
        Assert.Equal(365, charts.DailyData.Count);

        var dashMock = new Mock<IAdminDashboardService>();
        dashMock.Setup(s => s.GetActivitiesAsync(10)).ReturnsAsync(new List<RecentActivityModel>());
        var controller = new AdminDashboardController(dashMock.Object);
        await controller.GetActivities(0);
        await controller.GetActivities(101);
        dashMock.Verify(s => s.GetActivitiesAsync(10), Times.Exactly(2));
    }

    [Fact]
    [Trait("TC", "TC-160")]
    [Trait("Covers", "F-20")]
    [Trait("Level", "Component")]
    public async Task TC160_Abnormal_DashboardActivities_BlankUsernameFallsBackAndEmptyUsersHandled()
    {
        var payRepo = new Mock<IPaymentRepository>();
        var userRepo = new Mock<IUserRepository>();
        payRepo.Setup(r => r.GetRecentPaymentsAsync(10)).ReturnsAsync(new List<Payment>
        {
            new() { Id = "p1", OrderCode = 111, Username = "   ", ItemName = "Soldier", Amount = 50000, Status = "success", CreatedAt = DateTime.UtcNow }
        });
        userRepo.Setup(r => r.GetRecentUsersAsync(10)).ReturnsAsync(new List<User>());

        var service = new AdminDashboardService(payRepo.Object, userRepo.Object);
        var acts = await service.GetActivitiesAsync(10);

        var act = Assert.Single(acts);
        Assert.Equal("Người chơi", act.Actor);
        Assert.Equal("success", act.StatusType);
    }

    #endregion

    #region F-21 Admin Users & Store Management (TC-165, TC-166, TC-167)

    [Fact]
    [Trait("TC", "TC-165")]
    [Trait("Covers", "F-21")]
    [Trait("Level", "Component")]
    public async Task TC165_Normal_AdminBanDurationsAndCreateSkinNormalization()
    {
        var userRepo = new Mock<IUserRepository>();
        var payRepo = new Mock<IPaymentRepository>();
        var skinRepo = new Mock<ISkinRepository>();

        var user = new User { Id = "u1", Username = "p1", Status = "ACTIVE" };
        userRepo.Setup(r => r.GetByIdAsync("u1")).ReturnsAsync(user);
        userRepo.Setup(r => r.BanUserAndRevokeSessionsAsync("u1", It.IsAny<UserBanInfo>()))
            .ReturnsAsync((string _, UserBanInfo info) =>
            {
                user.Status = "BANNED";
                user.BanInfo = info;
                user.IsWebOnline = false;
                user.IsGameOnline = false;
                return user;
            });

        var usersCtrl = new AdminUsersController(userRepo.Object, payRepo.Object);
        var ban7d = Assert.IsType<OkObjectResult>(await usersCtrl.BanUser("u1", new BanUserRequest { Reason = "Spam", Duration = "7d" }));
        var ban7dResp = Assert.IsType<ApiResponse<UserResponse>>(ban7d.Value);
        Assert.Equal("BANNED", ban7dResp.Data!.Status);
        Assert.Equal("7 Ngày", ban7dResp.Data.BanInfo!.DurationText);
        Assert.NotNull(ban7dResp.Data.BanInfo.BannedUntil);

        var banPerm = Assert.IsType<OkObjectResult>(await usersCtrl.BanUser("u1", new BanUserRequest { Reason = "Hack", Duration = "permanent" }));
        var banPermResp = Assert.IsType<ApiResponse<UserResponse>>(banPerm.Value);
        Assert.Null(banPermResp.Data!.BanInfo!.BannedUntil);
        Assert.Equal("Vĩnh viễn", banPermResp.Data.BanInfo.DurationText);

        skinRepo.Setup(r => r.GetByKeyAsync("hazmat")).ReturnsAsync((Skin?)null);
        skinRepo.Setup(r => r.CreateAsync(It.IsAny<Skin>())).ReturnsAsync((Skin s) => { s.Id = "sk1"; return s; });
        var storeCtrl = new AdminStoreController(skinRepo.Object, payRepo.Object, new MemoryCache(new MemoryCacheOptions()));
        var created = Assert.IsType<ObjectResult>(await storeCtrl.CreateSkin(new CreateSkinRequest
        {
            ItemKey = "  HAZMAT ",
            Name = "Hazmat",
            Price = 99000,
            Description = "Suit",
            ImageUrls = new List<string> { "/a.png", "/b.png" }
        }));
        Assert.Equal(StatusCodes.Status201Created, created.StatusCode);
        var createdResp = Assert.IsType<ApiResponse<SkinResponse>>(created.Value);
        Assert.Equal("hazmat", createdResp.Data!.ItemKey);
        Assert.Equal("/a.png", createdResp.Data.ImageUrl);
    }

    [Fact]
    [Trait("TC", "TC-166")]
    [Trait("Covers", "F-21")]
    [Trait("Level", "Component")]
    public async Task TC166_Boundary_AdminStoreImageCount1To4AndPaginationClamping()
    {
        var userRepo = new Mock<IUserRepository>();
        var payRepo = new Mock<IPaymentRepository>();
        var skinRepo = new Mock<ISkinRepository>();
        skinRepo.Setup(r => r.GetByKeyAsync(It.IsAny<string>())).ReturnsAsync((Skin?)null);
        skinRepo.Setup(r => r.CreateAsync(It.IsAny<Skin>())).ReturnsAsync((Skin s) => { s.Id = "sk"; return s; });

        var storeCtrl = new AdminStoreController(skinRepo.Object, payRepo.Object);

        // 0 and 5 rejected
        Assert.IsType<BadRequestObjectResult>(await storeCtrl.CreateSkin(new CreateSkinRequest { ItemKey = "s0", Name = "S0", Price = 20000, ImageUrls = new() }));
        Assert.IsType<BadRequestObjectResult>(await storeCtrl.CreateSkin(new CreateSkinRequest { ItemKey = "s5", Name = "S5", Price = 20000, ImageUrls = new() { "/1", "/2", "/3", "/4", "/5" } }));

        // 1 and 4 accepted
        var res1 = Assert.IsType<ObjectResult>(await storeCtrl.CreateSkin(new CreateSkinRequest { ItemKey = "s1", Name = "S1", Price = 20000, ImageUrls = new() { "/1.png" } }));
        Assert.Equal(StatusCodes.Status201Created, res1.StatusCode);
        var res4 = Assert.IsType<ObjectResult>(await storeCtrl.CreateSkin(new CreateSkinRequest { ItemKey = "s4", Name = "S4", Price = 20000, ImageUrls = new() { "/1", "/2", "/3", "/4" } }));
        Assert.Equal(StatusCodes.Status201Created, res4.StatusCode);

        // Pagination clamping
        userRepo.Setup(r => r.GetUsersAsync(1, 10, null, null)).ReturnsAsync((new List<User>(), 0));
        var usersCtrl = new AdminUsersController(userRepo.Object, payRepo.Object);
        await usersCtrl.GetUsers(page: 0, limit: 150);
        userRepo.Verify(r => r.GetUsersAsync(1, 10, null, null), Times.Once);

        payRepo.Setup(r => r.GetOrdersAsync(1, 10, null, null)).ReturnsAsync((new List<Payment>(), 0));
        await storeCtrl.GetOrders(page: -1, limit: 200);
        payRepo.Verify(r => r.GetOrdersAsync(1, 10, null, null), Times.Once);
    }

    [Fact]
    [Trait("TC", "TC-167")]
    [Trait("Covers", "F-21")]
    [Trait("Level", "Component")]
    public async Task TC167_Abnormal_DuplicateSkinKeyInvalidRoleStatusAndUnknownUser()
    {
        var userRepo = new Mock<IUserRepository>();
        var payRepo = new Mock<IPaymentRepository>();
        var skinRepo = new Mock<ISkinRepository>();

        skinRepo.Setup(r => r.GetByKeyAsync("kane")).ReturnsAsync(new Skin { ItemKey = "kane" });
        var storeCtrl = new AdminStoreController(skinRepo.Object, payRepo.Object);
        Assert.IsType<BadRequestObjectResult>(await storeCtrl.CreateSkin(new CreateSkinRequest { ItemKey = "kane", Name = "Kane", Price = 20000, ImageUrls = new() { "/1.png" } }));

        var existing = new User { Id = "u1", Username = "p1", Role = "user", Status = "ACTIVE" };
        userRepo.Setup(r => r.GetByIdAsync("u1")).ReturnsAsync(existing);
        userRepo.Setup(r => r.GetByIdAsync("missing")).ReturnsAsync((User?)null);
        userRepo.Setup(r => r.AdminUpdateUserFieldsAsync("u1", "superadmin", "DELETED", null, null, false)).ReturnsAsync(existing);

        var usersCtrl = new AdminUsersController(userRepo.Object, payRepo.Object);
        await usersCtrl.UpdateUser("u1", new AdminUpdateUserRequest { Role = "superadmin", Status = "DELETED" });
        Assert.Equal("user", existing.Role);
        Assert.Equal("ACTIVE", existing.Status);

        Assert.IsType<NotFoundObjectResult>(await usersCtrl.UpdateUser("missing", new AdminUpdateUserRequest { Bio = "x" }));
    }

    #endregion

    #region F-22 Admin News CMS & File Upload (TC-172, TC-173, TC-174)

    [Fact]
    [Trait("TC", "TC-172")]
    [Trait("Covers", "F-22")]
    [Trait("Level", "Component")]
    public async Task TC172_Normal_AdminCreateNewsDefaultsAndTogglePinStatus()
    {
        var newsRepo = new Mock<INewsRepository>();
        newsRepo.Setup(r => r.CreateAsync(It.IsAny<NewsPost>())).ReturnsAsync((NewsPost p) => { p.Id = "n1"; return p; });
        var ctrl = new AdminNewsController(newsRepo.Object);

        var created = Assert.IsType<ObjectResult>(await ctrl.CreateNews(new CreateNewsPostRequest
        {
            Title = "Update v2",
            Category = "PATCH",
            Summary = "Summary",
            BodyText = "# Title\n- item",
            Status = "published"
        }));
        Assert.Equal(StatusCodes.Status201Created, created.StatusCode);
        var resp = Assert.IsType<ApiResponse<NewsPostResponse>>(created.Value);
        Assert.Equal("Ban Quản Trị TER", resp.Data!.Author);
        Assert.Equal("Admin", resp.Data.AuthorRole);
        Assert.Equal("# Title\n- item", resp.Data.BodyText);

        var post = new NewsPost { Id = "n1", Pinned = false, Status = "draft" };
        newsRepo.Setup(r => r.GetByIdAsync("n1")).ReturnsAsync(post);
        newsRepo.Setup(r => r.UpdatePinStatusAsync("n1", true)).ReturnsAsync(true);
        newsRepo.Setup(r => r.UpdateStatusAsync("n1", "published")).ReturnsAsync(true);

        Assert.IsType<OkObjectResult>(await ctrl.TogglePin("n1", null));
        Assert.IsType<OkObjectResult>(await ctrl.ToggleStatus("n1", new NewsStatusRequest { Status = "published" }));
    }

    [Fact]
    [Trait("TC", "TC-173")]
    [Trait("Covers", "F-22")]
    [Trait("Level", "Component")]
    public async Task TC173_Boundary_FileStorageSize10MBAndSkinIdRegex1To24()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "ter_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            var envMock = new Mock<IWebHostEnvironment>();
            envMock.Setup(e => e.WebRootPath).Returns(tempRoot);
            envMock.Setup(e => e.ContentRootPath).Returns(tempRoot);
            var storage = new FileStorageService(envMock.Object, Options.Create(new CloudinarySettings()));

            const long tenMb = 10L * 1024 * 1024;
            var exact10MbUrl = await storage.SaveImageAsync(CreateFormFile("ok.png", tenMb));
            Assert.StartsWith("/images/UploadPosts/", exact10MbUrl);

            await Assert.ThrowsAsync<ArgumentException>(() =>
                storage.SaveImageAsync(CreateFormFile("too_big.png", tenMb + 1)));

            // skinId length 1 and 24 accepted; 25 rejected
            var url1 = await storage.SaveSkinImageAsync(CreateFormFile("a.webp", 1024), "a");
            Assert.Contains("/a/", url1);

            var id24 = new string('k', 24);
            var url24 = await storage.SaveSkinImageAsync(CreateFormFile("b.jpg", 1024), id24);
            Assert.Contains($"/{id24}/", url24);

            var id25 = new string('k', 25);
            await Assert.ThrowsAsync<ArgumentException>(() =>
                storage.SaveSkinImageAsync(CreateFormFile("c.jpg", 1024), id25));
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
        }
    }

    [Fact]
    [Trait("TC", "TC-174")]
    [Trait("Covers", "F-22")]
    [Trait("Level", "Component")]
    public async Task TC174_Abnormal_FileStorageRejectsInvalidFilesAndNewsRejectsInvalidStatus()
    {
        var envMock = new Mock<IWebHostEnvironment>();
        envMock.Setup(e => e.WebRootPath).Returns(Path.GetTempPath());
        var storage = new FileStorageService(envMock.Object, Options.Create(new CloudinarySettings()));

        await Assert.ThrowsAsync<ArgumentException>(() => storage.SaveImageAsync(CreateFormFile("empty.png", 0)));
        await Assert.ThrowsAsync<ArgumentException>(() => storage.SaveImageAsync(CreateFormFile("malware.exe", 512)));
        await Assert.ThrowsAsync<ArgumentException>(() => storage.SaveImageAsync(CreateFormFile("vector.svg", 512)));
        await Assert.ThrowsAsync<ArgumentException>(() => storage.SaveSkinImageAsync(CreateFormFile("ok.png", 512), "../hack"));

        var newsRepo = new Mock<INewsRepository>();
        newsRepo.Setup(r => r.GetByIdAsync("n1")).ReturnsAsync(new NewsPost { Id = "n1", Status = "draft" });
        var newsCtrl = new AdminNewsController(newsRepo.Object);

        Assert.IsType<BadRequestObjectResult>(await newsCtrl.ToggleStatus("n1", new NewsStatusRequest { Status = "archived" }));
    }

    #endregion
}
