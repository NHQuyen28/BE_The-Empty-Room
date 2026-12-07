using Microsoft.Extensions.Options;
using Moq;
using TheEmptyRoom.Infrastructure.Exceptions;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;
using TheEmptyRoom.Infrastructure.Services;
using TheEmptyRoom.Infrastructure.Ultilities;
using Xunit;

namespace TheEmptyRoom.Tests;

public class AuthServiceTests
{
    private readonly Mock<IUserRepository> _userRepoMock;
    private readonly Mock<IOtpTokenRepository> _otpTokenRepoMock;
    private readonly JwtTokenGenerator _jwtTokenGenerator;
    private readonly Mock<EmailSender> _emailSenderMock;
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

        var configMock = new Mock<Microsoft.Extensions.Configuration.IConfiguration>();
        _emailSenderMock = new Mock<EmailSender>(configMock.Object);

        _authService = new AuthService(
            _userRepoMock.Object,
            _otpTokenRepoMock.Object,
            _jwtTokenGenerator,
            _emailSenderMock.Object);
    }

    [Fact]
    public async Task RegisterAsync_SetsCorrectDefaultFields()
    {
        // Arrange
        _userRepoMock.Setup(r => r.ExistsByUsernameAsync("survivor_test")).ReturnsAsync(false);
        _userRepoMock.Setup(r => r.ExistsByEmailAsync("test@emptyroom.com")).ReturnsAsync(false);

        User? capturedUser = null;
        _userRepoMock.Setup(r => r.CreateAsync(It.IsAny<User>()))
            .Callback<User>(u =>
            {
                u.Id = "new_user_id";
                capturedUser = u;
            })
            .ReturnsAsync((User u) => u);

        OtpToken? capturedOtp = null;
        _otpTokenRepoMock.Setup(r => r.UpsertAsync(It.IsAny<OtpToken>()))
            .Callback<OtpToken>(t => capturedOtp = t)
            .Returns(Task.CompletedTask);

        _emailSenderMock.Setup(e => e.SendEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .Returns(Task.CompletedTask);

        // Act
        var result = await _authService.RegisterAsync("survivor_test", "test@emptyroom.com", "Password123!");

        // Assert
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
        // Arrange
        _userRepoMock.Setup(r => r.ExistsByUsernameAsync("existing_user")).ReturnsAsync(true);

        // Act & Assert
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _authService.RegisterAsync("  existing_user  ", "new@emptyroom.com", "Password123!"));

        Assert.Contains("existing_user", ex.Message);
        _userRepoMock.Verify(r => r.ExistsByEmailAsync(It.IsAny<string>()), Times.Never);
        _userRepoMock.Verify(r => r.CreateAsync(It.IsAny<User>()), Times.Never);
    }

    [Fact]
    public async Task RegisterAsync_WhenEmailAlreadyExists_ThrowsInvalidOperationException()
    {
        // Arrange
        _userRepoMock.Setup(r => r.ExistsByUsernameAsync("new_user")).ReturnsAsync(false);
        _userRepoMock.Setup(r => r.ExistsByEmailAsync("taken@emptyroom.com")).ReturnsAsync(true);

        // Act & Assert
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _authService.RegisterAsync("new_user", "  TAKEN@EmptyRoom.com  ", "Password123!"));

        Assert.Contains("taken@emptyroom.com", ex.Message);
        _userRepoMock.Verify(r => r.CreateAsync(It.IsAny<User>()), Times.Never);
    }

    [Fact]
    public async Task LoginAsync_WhenUserIsBanned_ThrowsUserBannedException()
    {
        // Arrange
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

        // Act & Assert
        var ex = await Assert.ThrowsAsync<UserBannedException>(() =>
            _authService.LoginAsync("banned_user", "Password123!"));

        Assert.NotNull(ex.BanInfo);
        Assert.Equal("7d", ex.BanInfo.Duration);
        Assert.Contains("Cheating", ex.Message);
    }

    [Fact]
    public async Task LoginAsync_WhenValid_UpdatesLastLoginAndReturnsToken()
    {
        // Arrange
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
        _userRepoMock.Setup(r => r.TrySetOnlineAsync("user123", LoginPlatform.Web, It.IsAny<DateTime>(), It.IsAny<string?>())).ReturnsAsync(true);

        // Act
        var (user, token) = await _authService.LoginAsync("valid_user", "Password123!");

        // Assert
        Assert.NotNull(user);
        Assert.False(string.IsNullOrWhiteSpace(token));
        Assert.NotNull(user.LastLogin);
        Assert.True(user.IsWebOnline);
        Assert.False(user.IsGameOnline);
        Assert.False(string.IsNullOrWhiteSpace(user.ActiveWebSessionId));
        _userRepoMock.Verify(r => r.TrySetOnlineAsync("user123", LoginPlatform.Web, It.IsAny<DateTime>(), It.IsAny<string?>()), Times.Once);
    }

    [Fact]
    public async Task LoginAsync_WhenWebOnline_CanStillLoginOnGame()
    {
        // Arrange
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
        _userRepoMock.Setup(r => r.TrySetOnlineAsync("user123", LoginPlatform.Game, It.IsAny<DateTime>(), It.IsAny<string?>())).ReturnsAsync(true);

        // Act
        var (user, token) = await _authService.LoginAsync("valid_user", "Password123!", "game");

        // Assert
        Assert.NotNull(user);
        Assert.False(string.IsNullOrWhiteSpace(token));
        Assert.True(user.IsWebOnline);
        Assert.True(user.IsGameOnline);
        Assert.False(string.IsNullOrWhiteSpace(user.ActiveGameSessionId));
        _userRepoMock.Verify(r => r.TrySetOnlineAsync("user123", LoginPlatform.Game, It.IsAny<DateTime>(), It.IsAny<string?>()), Times.Once);
    }

    [Fact]
    public async Task LoginAsync_WhenAlreadyOnlineOnSamePlatform_ThrowsAccountAlreadyOnlineException()
    {
        // Arrange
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
        _userRepoMock.Setup(r => r.TrySetOnlineAsync("user123", LoginPlatform.Web, It.IsAny<DateTime>(), It.IsAny<string?>())).ReturnsAsync(false);

        // Act & Assert
        var ex = await Assert.ThrowsAsync<AccountAlreadyOnlineException>(() =>
            _authService.LoginAsync("valid_user", "Password123!", "web"));

        Assert.Equal(LoginPlatform.Web, ex.Platform);
    }

    [Fact]
    public async Task LoginAsync_WhenAlreadyOnlineOnGame_ThrowsAccountAlreadyOnlineException()
    {
        // Arrange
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
        _userRepoMock.Setup(r => r.TrySetOnlineAsync("user123", LoginPlatform.Game, It.IsAny<DateTime>(), It.IsAny<string?>())).ReturnsAsync(false);

        // Act & Assert
        var ex = await Assert.ThrowsAsync<AccountAlreadyOnlineException>(() =>
            _authService.LoginAsync("valid_user", "Password123!", "game"));

        Assert.Equal(LoginPlatform.Game, ex.Platform);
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
        // Arrange
        _userRepoMock.Setup(r => r.SetOfflineAsync("user123", LoginPlatform.Game, "sess-1")).Returns(Task.CompletedTask);

        // Act
        await _authService.LogoutAsync("user123", "GAME", "sess-1");

        // Assert
        _userRepoMock.Verify(r => r.SetOfflineAsync("user123", LoginPlatform.Game, "sess-1"), Times.Once);
    }

    [Fact]
    public async Task ProcessVerifyOtp_WhenPurposeIsRegister_ActivatesUserAndReturnsToken()
    {
        // Arrange
        var user = new User
        {
            Id = "user_reg",
            Username = "new_player",
            Email = "new_player@test.com",
            Status = "PENDING",
            IsEmailVerified = false
        };

        var otpToken = new OtpToken
        {
            UserId = "user_reg",
            Purpose = OtpPurpose.EmailVerification,
            Code = "123456",
            ExpiresAt = DateTime.UtcNow.AddMinutes(5)
        };

        _userRepoMock.Setup(r => r.GetByEmailAsync("new_player@test.com")).ReturnsAsync(user);
        _otpTokenRepoMock.Setup(r => r.GetAsync("user_reg", OtpPurpose.EmailVerification)).ReturnsAsync(otpToken);
        _userRepoMock.Setup(r => r.UpdateAsync(It.IsAny<User>())).Returns(Task.CompletedTask);
        _otpTokenRepoMock.Setup(r => r.DeleteAsync("user_reg", OtpPurpose.EmailVerification)).Returns(Task.CompletedTask);

        // Act
        var (verifiedUser, token, resetToken) = await _authService.ProcessVerifyOtpAsync(
            "new_player@test.com", "123456", "register");

        // Assert
        Assert.NotNull(verifiedUser);
        Assert.True(verifiedUser.IsEmailVerified);
        Assert.Equal("ACTIVE", verifiedUser.Status);
        Assert.False(string.IsNullOrEmpty(token));
        Assert.Null(resetToken);
        _otpTokenRepoMock.Verify(r => r.DeleteAsync("user_reg", OtpPurpose.EmailVerification), Times.Once);
    }

    [Fact]
    public async Task ProcessVerifyOtp_WhenPurposeIsResetPassword_IssuesResetToken()
    {
        // Arrange
        var user = new User
        {
            Id = "user_reset",
            Username = "forgot_player",
            Email = "forgot@test.com",
            Status = "ACTIVE",
            IsEmailVerified = true
        };

        var otpToken = new OtpToken
        {
            UserId = "user_reset",
            Purpose = OtpPurpose.ResetPassword,
            Code = "654321",
            ExpiresAt = DateTime.UtcNow.AddMinutes(5)
        };

        OtpToken? savedResetToken = null;
        _userRepoMock.Setup(r => r.GetByEmailAsync("forgot@test.com")).ReturnsAsync(user);
        _otpTokenRepoMock.Setup(r => r.GetAsync("user_reset", OtpPurpose.ResetPassword)).ReturnsAsync(otpToken);
        _otpTokenRepoMock.Setup(r => r.DeleteAsync("user_reset", OtpPurpose.ResetPassword)).Returns(Task.CompletedTask);
        _otpTokenRepoMock.Setup(r => r.UpsertAsync(It.Is<OtpToken>(t => t.Purpose == OtpPurpose.PasswordResetToken)))
            .Callback<OtpToken>(t => savedResetToken = t)
            .Returns(Task.CompletedTask);

        // Act
        var (verifiedUser, token, resetToken) = await _authService.ProcessVerifyOtpAsync(
            "forgot@test.com", "654321", "reset_password");

        // Assert
        Assert.Null(verifiedUser);
        Assert.Null(token);
        Assert.False(string.IsNullOrWhiteSpace(resetToken));
        Assert.NotNull(savedResetToken);
        Assert.Equal(resetToken, savedResetToken.Code);
        _otpTokenRepoMock.Verify(r => r.DeleteAsync("user_reset", OtpPurpose.ResetPassword), Times.Once);
    }

    [Fact]
    public async Task ResetPasswordAsync_WithValidResetToken_UpdatesPassword()
    {
        // Arrange
        var validToken = "valid_secret_reset_token_64chars";
        var user = new User
        {
            Id = "user_reset",
            Username = "player",
            Email = "player@test.com",
            Password = PasswordHasher.HashPassword("OldPassword123!")
        };

        var resetTokenDoc = new OtpToken
        {
            UserId = "user_reset",
            Purpose = OtpPurpose.PasswordResetToken,
            Code = validToken,
            ExpiresAt = DateTime.UtcNow.AddMinutes(5)
        };

        _userRepoMock.Setup(r => r.GetByEmailAsync("player@test.com")).ReturnsAsync(user);
        _otpTokenRepoMock.Setup(r => r.GetAsync("user_reset", OtpPurpose.PasswordResetToken)).ReturnsAsync(resetTokenDoc);
        _otpTokenRepoMock.Setup(r => r.GetAsync("user_reset", OtpPurpose.ResetPassword)).ReturnsAsync((OtpToken?)null);
        _userRepoMock.Setup(r => r.UpdateAsync(It.IsAny<User>())).Returns(Task.CompletedTask);

        // Act
        await _authService.ResetPasswordAsync("player@test.com", validToken, "NewSecurePassword456!");

        // Assert
        Assert.True(PasswordHasher.VerifyPassword("NewSecurePassword456!", user.Password));
        _otpTokenRepoMock.Verify(r => r.DeleteAsync("user_reset", OtpPurpose.PasswordResetToken), Times.Once);
        _otpTokenRepoMock.Verify(r => r.DeleteAsync("user_reset", OtpPurpose.ResetPassword), Times.Once);
    }

    [Fact]
    public async Task UpdateProfileAsync_UpdatesDisplayNameAndBio()
    {
        // Arrange
        var user = new User
        {
            Id = "user1",
            Username = "agent_x",
            DisplayName = "Agent X",
            Bio = "Old bio"
        };

        _userRepoMock.Setup(r => r.GetByIdAsync("user1")).ReturnsAsync(user);
        _userRepoMock.Setup(r => r.UpdateAsync(It.IsAny<User>())).Returns(Task.CompletedTask);

        // Act
        var updated = await _authService.UpdateProfileAsync("user1", "Special Agent X", "Anomaly Level 0 Specialist");

        // Assert
        Assert.Equal("Special Agent X", updated.DisplayName);
        Assert.Equal("Anomaly Level 0 Specialist", updated.Bio);
    }

    [Fact]
    public async Task ChangePasswordAsync_ValidatesCurrentPasswordAndChangesIt()
    {
        // Arrange
        var user = new User
        {
            Id = "user1",
            Username = "agent_x",
            Password = PasswordHasher.HashPassword("CurrentPass123!")
        };

        _userRepoMock.Setup(r => r.GetByIdAsync("user1")).ReturnsAsync(user);
        _userRepoMock.Setup(r => r.UpdateAsync(It.IsAny<User>())).Returns(Task.CompletedTask);

        // Act
        await _authService.ChangePasswordAsync("user1", "CurrentPass123!", "BrandNewPass789!");

        // Assert
        Assert.True(PasswordHasher.VerifyPassword("BrandNewPass789!", user.Password));
    }
}
