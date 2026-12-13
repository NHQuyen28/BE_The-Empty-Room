using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Exceptions;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;
using TheEmptyRoom.Infrastructure.Services;
using TheEmptyRoom.Infrastructure.Utilities;
using Xunit;

namespace TheEmptyRoom.Tests;

public class AuthServiceTests
{
    private readonly Mock<IUserRepository> _userRepoMock;
    private readonly Mock<IOtpTokenRepository> _otpTokenRepoMock;
    private readonly JwtTokenGenerator _jwtTokenGenerator;
    private readonly Mock<EmailSender> _emailSenderMock;
    private readonly OtpService _otpService;
    private readonly SessionService _sessionService;
    private readonly UserProfileService _userProfileService;
    private readonly AuthService _authService;

    public AuthServiceTests()
    {
        _userRepoMock = new Mock<IUserRepository>();
        _otpTokenRepoMock = new Mock<IOtpTokenRepository>();

        var jwtSettings = Options.Create(new JwtSettings
        {
            SecretKey = "TestSecretKeyForAuthServiceTests_MustBeLongEnough123456!",
            Issuer = "TestIssuer",
            Audience = "TestAudience",
            ExpiryInDays = 7
        });
        _jwtTokenGenerator = new JwtTokenGenerator(jwtSettings);

        var authOptions = Options.Create(new AuthOptions());
        var httpClientFactoryMock = new Mock<IHttpClientFactory>();
        var emailOptions = Options.Create(new EmailSettings());
        var configMock = new Mock<IConfiguration>();
        _emailSenderMock = new Mock<EmailSender>(
            httpClientFactoryMock.Object,
            emailOptions,
            configMock.Object,
            NullLogger<EmailSender>.Instance);

        var envMock = new Mock<IHostEnvironment>();
        envMock.Setup(e => e.EnvironmentName).Returns(Environments.Production);

        _otpService = new OtpService(_otpTokenRepoMock.Object, authOptions);
        _sessionService = new SessionService(
            _userRepoMock.Object,
            _jwtTokenGenerator,
            authOptions,
            NullLogger<SessionService>.Instance);
        _userProfileService = new UserProfileService(_userRepoMock.Object);

        _authService = new AuthService(
            _userRepoMock.Object,
            _otpService,
            _sessionService,
            _jwtTokenGenerator,
            _emailSenderMock.Object,
            NullLogger<AuthService>.Instance,
            envMock.Object);
    }

    [Fact]
    public async Task RegisterAsync_SetsCorrectDefaultFields()
    {
        _userRepoMock.Setup(r => r.ExistsByUsernameAsync("survivor_test")).ReturnsAsync(false);
        _userRepoMock.Setup(r => r.ExistsByEmailAsync("test@emptyroom.com")).ReturnsAsync(false);

        _userRepoMock.Setup(r => r.CreateAsync(It.IsAny<User>()))
            .Callback<User>(u => u.Id = "new_user_id")
            .ReturnsAsync((User u) => u);

        OtpToken? capturedOtp = null;
        _otpTokenRepoMock.Setup(r => r.UpsertAsync(It.IsAny<OtpToken>()))
            .Callback<OtpToken>(t => capturedOtp = t)
            .Returns(Task.CompletedTask);

        _emailSenderMock.Setup(e => e.SendEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .Returns(Task.CompletedTask);

        var result = await _authService.RegisterAsync("survivor_test", "test@emptyroom.com", "Password123!");

        Assert.NotNull(result);
        Assert.Equal("survivor_test", result.Username);
        Assert.Equal("test@emptyroom.com", result.Email);
        Assert.Equal("user", result.Role);
        Assert.Equal("PENDING", result.Status);
        Assert.False(result.IsEmailVerified);
        Assert.Single(result.OwnedItemKeys, DefaultSkins.DefaultCharacterId);
        Assert.Equal(0, result.TotalSpent);
        Assert.Equal(0, result.OrderCount);
        Assert.NotNull(capturedOtp);
        Assert.Equal("new_user_id", capturedOtp.UserId);
        Assert.Equal(OtpPurpose.EmailVerification, capturedOtp.Purpose);
        Assert.False(string.IsNullOrEmpty(capturedOtp.Code));
    }

    [Fact]
    public async Task RegisterAsync_WhenUsernameAlreadyExists_ThrowsInvalidOperationException()
    {
        _userRepoMock.Setup(r => r.ExistsByUsernameAsync("existing_user")).ReturnsAsync(true);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _authService.RegisterAsync("  existing_user  ", "new@emptyroom.com", "Password123!"));

        Assert.Contains("existing_user", ex.Message);
        _userRepoMock.Verify(r => r.ExistsByEmailAsync(It.IsAny<string>()), Times.Never);
        _userRepoMock.Verify(r => r.CreateAsync(It.IsAny<User>()), Times.Never);
    }

    [Fact]
    public async Task RegisterAsync_WhenEmailAlreadyExists_ThrowsInvalidOperationException()
    {
        _userRepoMock.Setup(r => r.ExistsByUsernameAsync("new_user")).ReturnsAsync(false);
        _userRepoMock.Setup(r => r.ExistsByEmailAsync("taken@emptyroom.com")).ReturnsAsync(true);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _authService.RegisterAsync("new_user", "  TAKEN@EmptyRoom.com  ", "Password123!"));

        Assert.Contains("taken@emptyroom.com", ex.Message);
        _userRepoMock.Verify(r => r.CreateAsync(It.IsAny<User>()), Times.Never);
    }

    [Fact]
    public async Task LoginAsync_WhenUserIsBanned_ThrowsUserBannedException()
    {
        var bannedUser = new User
        {
            Id = "user123",
            Username = "banned_user",
            Email = "banned@test.com",
            Password = PasswordHasher.HashPassword("Password123!"),
            Status = "BANNED",
            IsEmailVerified = true,
            BanInfo = new UserBanInfo
            {
                Reason = "Cheating / Altering reality coordinates",
                Duration = "7d",
                DurationText = "7 Ngày",
                BannedAt = DateTime.UtcNow,
                BannedUntil = DateTime.UtcNow.AddDays(7)
            }
        };

        _userRepoMock.Setup(r => r.GetByUsernameOrEmailAsync("banned_user")).ReturnsAsync(bannedUser);

        var ex = await Assert.ThrowsAsync<UserBannedException>(() =>
            _authService.LoginAsync("banned_user", "Password123!"));

        Assert.NotNull(ex.BanInfo);
        Assert.Equal("7d", ex.BanInfo.Duration);
        Assert.Contains("Cheating", ex.Message);
    }

    [Fact]
    public async Task LoginAsync_WhenValid_UpdatesLastLoginAndReturnsToken()
    {
        var activeUser = new User
        {
            Id = "user123",
            Username = "valid_user",
            Email = "valid@test.com",
            Password = PasswordHasher.HashPassword("Password123!"),
            Status = "ACTIVE",
            IsEmailVerified = true,
            Role = "user"
        };

        _userRepoMock.Setup(r => r.GetByUsernameOrEmailAsync("valid_user")).ReturnsAsync(activeUser);
        _userRepoMock.Setup(r => r.TrySetOnlineAsync("user123", LoginPlatform.Web, It.IsAny<DateTime>(), It.IsAny<string?>(), It.IsAny<TimeSpan?>(), It.IsAny<string?>())).ReturnsAsync(true);

        var (user, token) = await _authService.LoginAsync("valid_user", "Password123!");

        Assert.NotNull(user);
        Assert.False(string.IsNullOrWhiteSpace(token));
        Assert.NotNull(user.LastLogin);
        Assert.True(user.IsWebOnline);
        Assert.False(user.IsGameOnline);
        Assert.False(string.IsNullOrWhiteSpace(user.ActiveWebSessionId));
        _userRepoMock.Verify(r => r.TrySetOnlineAsync("user123", LoginPlatform.Web, It.IsAny<DateTime>(), It.IsAny<string?>(), It.IsAny<TimeSpan?>(), It.IsAny<string?>()), Times.Once);
    }

    [Fact]
    public async Task LoginAsync_WhenWebOnline_CanStillLoginOnGame()
    {
        var activeUser = new User
        {
            Id = "user123",
            Username = "valid_user",
            Email = "valid@test.com",
            Password = PasswordHasher.HashPassword("Password123!"),
            Status = "ACTIVE",
            IsEmailVerified = true,
            IsWebOnline = true,
            IsGameOnline = false,
            Role = "user"
        };

        _userRepoMock.Setup(r => r.GetByUsernameOrEmailAsync("valid_user")).ReturnsAsync(activeUser);
        _userRepoMock.Setup(r => r.TrySetOnlineAsync("user123", LoginPlatform.Game, It.IsAny<DateTime>(), It.IsAny<string?>(), It.IsAny<TimeSpan?>(), It.IsAny<string?>())).ReturnsAsync(true);

        var (user, token) = await _authService.LoginAsync("valid_user", "Password123!", "game");

        Assert.NotNull(user);
        Assert.False(string.IsNullOrWhiteSpace(token));
        Assert.True(user.IsWebOnline);
        Assert.True(user.IsGameOnline);
        Assert.False(string.IsNullOrWhiteSpace(user.ActiveGameSessionId));
        _userRepoMock.Verify(r => r.TrySetOnlineAsync("user123", LoginPlatform.Game, It.IsAny<DateTime>(), It.IsAny<string?>(), It.IsAny<TimeSpan?>(), It.IsAny<string?>()), Times.Once);
    }

    [Fact]
    public async Task LoginAsync_WhenAlreadyOnlineOnSamePlatform_ThrowsAccountAlreadyOnlineException()
    {
        var activeUser = new User
        {
            Id = "user123",
            Username = "valid_user",
            Email = "valid@test.com",
            Password = PasswordHasher.HashPassword("Password123!"),
            Status = "ACTIVE",
            IsEmailVerified = true,
            IsWebOnline = true,
            Role = "user"
        };

        _userRepoMock.Setup(r => r.GetByUsernameOrEmailAsync("valid_user")).ReturnsAsync(activeUser);
        _userRepoMock.Setup(r => r.TrySetOnlineAsync("user123", LoginPlatform.Web, It.IsAny<DateTime>(), It.IsAny<string?>(), It.IsAny<TimeSpan?>(), It.IsAny<string?>())).ReturnsAsync(false);

        var ex = await Assert.ThrowsAsync<AccountAlreadyOnlineException>(() =>
            _authService.LoginAsync("valid_user", "Password123!", "web"));

        Assert.Equal(LoginPlatform.Web, ex.Platform);
        Assert.False(ex.CanTakeover);
        Assert.False(ex.RequiresOtp);
        Assert.Null(ex.MaskedEmail);
    }

    [Fact]
    public async Task LoginAsync_WhenAlreadyOnlineOnGame_ThrowsAccountAlreadyOnlineException()
    {
        var activeUser = new User
        {
            Id = "user123",
            Username = "valid_user",
            Email = "valid@test.com",
            Password = PasswordHasher.HashPassword("Password123!"),
            Status = "ACTIVE",
            IsEmailVerified = true,
            IsGameOnline = true,
            Role = "user"
        };

        _userRepoMock.Setup(r => r.GetByUsernameOrEmailAsync("valid_user")).ReturnsAsync(activeUser);
        _userRepoMock.Setup(r => r.TrySetOnlineAsync("user123", LoginPlatform.Game, It.IsAny<DateTime>(), It.IsAny<string?>(), It.IsAny<TimeSpan?>(), It.IsAny<string?>())).ReturnsAsync(false);

        var ex = await Assert.ThrowsAsync<AccountAlreadyOnlineException>(() =>
            _authService.LoginAsync("valid_user", "Password123!", "game"));

        Assert.Equal(LoginPlatform.Game, ex.Platform);
        Assert.True(ex.CanTakeover);
        Assert.True(ex.RequiresOtp);
        Assert.Equal("v***@test.com", ex.MaskedEmail);
    }

    [Fact]
    public async Task LoginAsync_WithInvalidPlatform_ThrowsArgumentException()
    {
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _authService.LoginAsync("valid_user", "Password123!", "mobile"));
    }

    [Fact]
    public async Task LogoutAsync_ClearsOnlineFlagForPlatform()
    {
        _userRepoMock.Setup(r => r.SetOfflineAsync("user123", LoginPlatform.Game, "sess-1")).Returns(Task.CompletedTask);

        await _sessionService.LogoutAsync("user123", "GAME", "sess-1");

        _userRepoMock.Verify(r => r.SetOfflineAsync("user123", LoginPlatform.Game, "sess-1"), Times.Once);
    }

    [Fact]
    public async Task ProcessVerifyOtp_WhenPurposeIsRegister_ActivatesUserAtomicallyAndReturnsToken()
    {
        var user = new User
        {
            Id = "user_reg",
            Username = "new_player",
            Email = "new_player@test.com",
            Status = "PENDING",
            IsEmailVerified = false
        };

        _userRepoMock.Setup(r => r.GetByEmailAsync("new_player@test.com")).ReturnsAsync(user);
        _otpTokenRepoMock.Setup(r => r.ValidateAndConsumeAtomicAsync(
                "user_reg", OtpPurpose.EmailVerification, "123456", It.IsAny<DateTime>(), 5, true))
            .ReturnsAsync(OtpConsumeStatus.Success);
        _userRepoMock.Setup(r => r.ActivateUserAsync(
                "user_reg", LoginPlatform.Web, It.IsAny<string?>(), It.IsAny<DateTime?>(), DefaultSkins.DefaultCharacterId))
            .ReturnsAsync((string id, string? plat, string? sid, DateTime? ts, string key) =>
            {
                user.IsEmailVerified = true;
                user.Status = "ACTIVE";
                user.IsWebOnline = true;
                user.ActiveWebSessionId = sid;
                return user;
            });

        var (verifiedUser, token, resetToken) = await _authService.ProcessVerifyOtpAsync(
            "new_player@test.com", "123456", "register");

        Assert.NotNull(verifiedUser);
        Assert.True(verifiedUser.IsEmailVerified);
        Assert.Equal("ACTIVE", verifiedUser.Status);
        Assert.False(string.IsNullOrEmpty(token));
        Assert.Null(resetToken);
        _userRepoMock.Verify(r => r.ActivateUserAsync(
            "user_reg", LoginPlatform.Web, It.IsAny<string?>(), It.IsAny<DateTime?>(), DefaultSkins.DefaultCharacterId), Times.Once);
    }

    [Fact]
    public async Task ProcessVerifyOtp_WhenPurposeIsResetPassword_IssuesResetToken()
    {
        var user = new User
        {
            Id = "user_reset",
            Username = "forgot_player",
            Email = "forgot@test.com",
            Status = "ACTIVE",
            IsEmailVerified = true
        };

        OtpToken? savedResetToken = null;
        _userRepoMock.Setup(r => r.GetByEmailAsync("forgot@test.com")).ReturnsAsync(user);
        _otpTokenRepoMock.Setup(r => r.ValidateAndConsumeAtomicAsync(
                "user_reset", OtpPurpose.ResetPassword, "654321", It.IsAny<DateTime>(), 5, true))
            .ReturnsAsync(OtpConsumeStatus.Success);
        _otpTokenRepoMock.Setup(r => r.UpsertAsync(It.Is<OtpToken>(t => t.Purpose == OtpPurpose.PasswordResetToken)))
            .Callback<OtpToken>(t => savedResetToken = t)
            .Returns(Task.CompletedTask);

        var (verifiedUser, token, resetToken) = await _authService.ProcessVerifyOtpAsync(
            "forgot@test.com", "654321", "reset_password");

        Assert.Null(verifiedUser);
        Assert.Null(token);
        Assert.False(string.IsNullOrWhiteSpace(resetToken));
        Assert.NotNull(savedResetToken);
        Assert.Equal(resetToken, savedResetToken.Code);
    }

    [Fact]
    public async Task ResetPasswordAsync_WithValidResetToken_UpdatesPasswordAtomicallyAndRevokesSessions()
    {
        var validToken = "valid_secret_reset_token_64chars";
        var user = new User
        {
            Id = "user_reset",
            Username = "player",
            Email = "player@test.com",
            Password = PasswordHasher.HashPassword("OldPassword123!")
        };

        string? capturedHash = null;
        _userRepoMock.Setup(r => r.GetByEmailAsync("player@test.com")).ReturnsAsync(user);
        _otpTokenRepoMock.Setup(r => r.ValidateAndConsumeAtomicAsync(
                "user_reset", OtpPurpose.PasswordResetToken, validToken, It.IsAny<DateTime>(), 5, true))
            .ReturnsAsync(OtpConsumeStatus.Success);
        _userRepoMock.Setup(r => r.UpdatePasswordAndRevokeSessionsAsync("user_reset", It.IsAny<string>()))
            .Callback<string, string>((_, hash) => capturedHash = hash)
            .ReturnsAsync(true);

        await _authService.ResetPasswordAsync("player@test.com", validToken, "NewSecurePassword456!");

        Assert.NotNull(capturedHash);
        Assert.True(PasswordHasher.VerifyPassword("NewSecurePassword456!", capturedHash));
        _userRepoMock.Verify(r => r.UpdatePasswordAndRevokeSessionsAsync("user_reset", It.IsAny<string>()), Times.Once);
        _otpTokenRepoMock.Verify(r => r.DeleteAsync("user_reset", OtpPurpose.ResetPassword), Times.Once);
    }

    [Fact]
    public async Task UpdateProfileAsync_UpdatesDisplayNameAndBioAtomically()
    {
        var user = new User
        {
            Id = "user1",
            Username = "agent_x",
            DisplayName = "Special Agent X",
            Bio = "Anomaly Level 0 Specialist"
        };

        _userRepoMock.Setup(r => r.UpdateProfileFieldsAsync("user1", "Special Agent X", "Anomaly Level 0 Specialist"))
            .ReturnsAsync(user);

        var updated = await _userProfileService.UpdateProfileAsync("user1", "Special Agent X", "Anomaly Level 0 Specialist");

        Assert.Equal("Special Agent X", updated.DisplayName);
        Assert.Equal("Anomaly Level 0 Specialist", updated.Bio);
    }

    [Fact]
    public async Task ChangePasswordAsync_ValidatesCurrentPasswordAndRevokesSessions()
    {
        var user = new User
        {
            Id = "user1",
            Username = "agent_x",
            Password = PasswordHasher.HashPassword("CurrentPass123!")
        };

        _userRepoMock.Setup(r => r.GetByIdAsync("user1")).ReturnsAsync(user);
        _userRepoMock.Setup(r => r.UpdatePasswordAndRevokeSessionsAsync("user1", It.IsAny<string>())).ReturnsAsync(true);

        await _userProfileService.ChangePasswordAsync("user1", "CurrentPass123!", "BrandNewPass789!");

        Assert.True(PasswordHasher.VerifyPassword("BrandNewPass789!", user.Password));
        _userRepoMock.Verify(r => r.UpdatePasswordAndRevokeSessionsAsync("user1", It.IsAny<string>()), Times.Once);
    }
}
