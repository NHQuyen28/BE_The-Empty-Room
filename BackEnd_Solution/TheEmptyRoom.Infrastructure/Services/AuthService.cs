using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Exceptions;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;
using TheEmptyRoom.Infrastructure.Ultilities;

namespace TheEmptyRoom.Infrastructure.Services;

public class AuthService : IAuthService
{
    private readonly IUserRepository _userRepository;
    private readonly IOtpService _otpService;
    private readonly ISessionService _sessionService;
    private readonly JwtTokenGenerator _jwtTokenGenerator;
    private readonly EmailSender _emailSender;
    private readonly ILogger<AuthService> _logger;
    private readonly IHostEnvironment _hostEnvironment;

    public AuthService(
        IUserRepository userRepository,
        IOtpService otpService,
        ISessionService sessionService,
        JwtTokenGenerator jwtTokenGenerator,
        EmailSender emailSender,
        ILogger<AuthService> logger,
        IHostEnvironment hostEnvironment)
    {
        _userRepository = userRepository;
        _otpService = otpService;
        _sessionService = sessionService;
        _jwtTokenGenerator = jwtTokenGenerator;
        _emailSender = emailSender;
        _logger = logger;
        _hostEnvironment = hostEnvironment;
    }

    public async Task<User> RegisterAsync(string username, string email, string password)
    {
        var trimmedUsername = username.Trim();
        var trimmedEmail = email.Trim().ToLowerInvariant();

        if (await _userRepository.ExistsByUsernameAsync(trimmedUsername))
        {
            throw new InvalidOperationException($"Username '{trimmedUsername}' is already taken.");
        }

        if (await _userRepository.ExistsByEmailAsync(trimmedEmail))
        {
            throw new InvalidOperationException($"Email '{trimmedEmail}' is already registered.");
        }

        var hashedPassword = PasswordHasher.HashPassword(password);
        var newUser = new User
        {
            Username = trimmedUsername,
            DisplayName = trimmedUsername,
            Email = trimmedEmail,
            Password = hashedPassword,
            Role = "user",
            Status = "PENDING",
            IsEmailVerified = false,
            OwnedItemKeys = new List<string> { DefaultSkins.DefaultCharacterId },
            TotalSpent = 0,
            OrderCount = 0,
            CreatedAt = DateTime.UtcNow
        };

        User createdUser;
        try
        {
            createdUser = await _userRepository.CreateAsync(newUser);
        }
        catch (MongoWriteException ex) when (ex.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            throw new InvalidOperationException("A user with this username or email already exists.", ex);
        }

        var otp = await _otpService.IssueOtpAsync(createdUser.Id!, OtpPurpose.EmailVerification);
        var body = EmailTemplates.GenerateVerifyAccountEmail(createdUser.Username, otp);

        // Send verification email asynchronously so the registration HTTP response stays fast.
        _ = Task.Run(async () =>
        {
            try
            {
                await _emailSender.SendEmailAsync(createdUser.Email, "[THE EMPTY ROOM] Mã Xác Thực Kích Hoạt Tài Khoản", body);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send verification email to {Email}.", createdUser.Email);
                LogDevelopmentOtpOnly(createdUser.Username, OtpPurpose.EmailVerification, otp);
            }
        });

        return createdUser;
    }

    public async Task<(User User, string Token)> LoginAsync(string usernameOrEmail, string password, string? platform = null)
    {
        var normalizedPlatform = LoginPlatform.Normalize(platform);
        var trimmedIdentifier = usernameOrEmail.Trim();
        var user = await _userRepository.GetByUsernameOrEmailAsync(trimmedIdentifier);

        if (user == null)
        {
            throw new UnauthorizedAccessException("Invalid username/email or password.");
        }

        var isPasswordValid = PasswordHasher.VerifyPassword(password, user.Password);
        if (!isPasswordValid)
        {
            throw new UnauthorizedAccessException("Invalid username/email or password.");
        }

        // Unified ban check with automatic unban when temporary BanInfo.BannedUntil has elapsed
        await _sessionService.EnsureNotBannedOrAutoUnbanAsync(user);

        if (!user.IsEmailVerified)
        {
            if (!await _otpService.HasActiveOtpAsync(user.Id!, OtpPurpose.EmailVerification))
            {
                var newOtp = await _otpService.IssueOtpAsync(user.Id!, OtpPurpose.EmailVerification);
                var emailBody = EmailTemplates.GenerateVerifyAccountEmail(user.Username, newOtp);
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await _emailSender.SendEmailAsync(user.Email, "[THE EMPTY ROOM] Mã Xác Thực Kích Hoạt Tài Khoản", emailBody);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Failed sending unverified login OTP to {Email}.", user.Email);
                        LogDevelopmentOtpOnly(user.Username, OtpPurpose.EmailVerification, newOtp);
                    }
                });
            }

            throw new AccountNotVerifiedException(user.Email, user.Username, "Tài khoản chưa được kích hoạt. Vui lòng xác thực mã OTP gửi về email.");
        }

        return await _sessionService.StartSessionAsync(user, normalizedPlatform);
    }

    public async Task GenerateAndSendOtpAsync(string email)
    {
        var trimmedEmail = email.Trim().ToLowerInvariant();
        var user = await _userRepository.GetByEmailAsync(trimmedEmail);

        // Prevent user enumeration and only send to verified accounts
        if (user == null || !user.IsEmailVerified) return;

        var otp = await _otpService.IssueOtpAsync(user.Id!, OtpPurpose.ResetPassword, enforceCooldown: true);
        var body = EmailTemplates.GenerateResetPasswordEmail(user.Username, otp);
        try
        {
            await _emailSender.SendEmailAsync(user.Email, "[THE EMPTY ROOM] Mã Xác Thực Đặt Lại Mật Khẩu", body);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send reset OTP email for {Email}.", user.Email);
            LogDevelopmentOtpOnly(user.Username, OtpPurpose.ResetPassword, otp);
        }
    }

    public async Task<bool> VerifyOtpAsync(string email, string otp)
    {
        var trimmedEmail = email.Trim().ToLowerInvariant();
        var user = await _userRepository.GetByEmailAsync(trimmedEmail);
        if (user == null) return false;

        return await _otpService.ValidateBooleanAsync(user.Id!, OtpPurpose.ResetPassword, otp, deleteOnSuccess: false);
    }

    public async Task<(User? User, string? Token, string? ResetToken)> ProcessVerifyOtpAsync(string email, string otpCode, string? purpose, string? platform = null)
    {
        var normalizedPlatform = LoginPlatform.Normalize(platform);
        var trimmedEmail = email.Trim().ToLowerInvariant();
        var user = await _userRepository.GetByEmailAsync(trimmedEmail);
        if (user == null)
        {
            throw new InvalidOperationException("User not found.");
        }

        var isReset = string.Equals(purpose, "reset_password", StringComparison.OrdinalIgnoreCase);

        if (isReset)
        {
            await _otpService.ValidateAndConsumeOrThrowAsync(
                user.Id!,
                OtpPurpose.ResetPassword,
                otpCode,
                "OTP has expired or is invalid. Please request a new OTP.",
                "Invalid OTP code.");

            var resetToken = await _otpService.IssuePasswordResetTokenAsync(user.Id!);
            return (null, null, resetToken);
        }
        else
        {
            await _otpService.ValidateAndConsumeOrThrowAsync(
                user.Id!,
                OtpPurpose.EmailVerification,
                otpCode,
                "Verification code has expired. Please request a new code.",
                "Invalid verification code.");

            var now = DateTime.UtcNow;
            var sessionId = Guid.NewGuid().ToString();

            var activatedUser = await _userRepository.ActivateUserAsync(
                user.Id!,
                normalizedPlatform,
                sessionId,
                now,
                DefaultSkins.DefaultCharacterId) ?? user;

            var token = _jwtTokenGenerator.GenerateToken(activatedUser, normalizedPlatform, sessionId);
            return (activatedUser, token, null);
        }
    }

    public async Task ResetPasswordAsync(string email, string otpOrToken, string newPassword)
    {
        var trimmedEmail = email.Trim().ToLowerInvariant();
        var user = await _userRepository.GetByEmailAsync(trimmedEmail);
        if (user == null)
        {
            throw new InvalidOperationException("User not found.");
        }

        await _otpService.ValidateAndConsumeResetCredentialOrThrowAsync(user.Id!, otpOrToken);

        var hashedPassword = PasswordHasher.HashPassword(newPassword);
        await _userRepository.UpdatePasswordAndRevokeSessionsAsync(user.Id!, hashedPassword);
        user.Password = hashedPassword;
    }

    [Obsolete("Use /api/auth/verify-otp instead")]
    public async Task<bool> VerifyEmailAsync(string email, string otp)
    {
        var trimmedEmail = email.Trim().ToLowerInvariant();
        var user = await _userRepository.GetByEmailAsync(trimmedEmail);
        if (user == null) return false;

        var isValid = await _otpService.ValidateBooleanAsync(user.Id!, OtpPurpose.EmailVerification, otp, deleteOnSuccess: true);
        if (!isValid) return false;

        await _userRepository.ActivateUserAsync(user.Id!);
        return true;
    }

    public async Task ResendVerificationOtpAsync(string email)
    {
        var trimmedEmail = email.Trim().ToLowerInvariant();
        var user = await _userRepository.GetByEmailAsync(trimmedEmail);
        if (user == null)
        {
            _logger.LogDebug("Resend verification OTP skipped: user not found for email {Email}.", trimmedEmail);
            return; // Prevent user enumeration
        }

        if (user.IsEmailVerified)
        {
            _logger.LogDebug("Resend verification OTP skipped: account {UserId} is already verified.", user.Id);
            return;
        }

        var newOtp = await _otpService.IssueOtpAsync(user.Id!, OtpPurpose.EmailVerification, enforceCooldown: true);
        var emailBody = EmailTemplates.GenerateVerifyAccountEmail(user.Username, newOtp);
        try
        {
            await _emailSender.SendEmailAsync(user.Email, "[THE EMPTY ROOM] Gửi Lại Mã Xác Thực Kích Hoạt", emailBody);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to resend verification OTP email for {Email}.", user.Email);
            LogDevelopmentOtpOnly(user.Username, OtpPurpose.EmailVerification, newOtp);
        }
    }

    public async Task ResendForgotPasswordOtpAsync(string email)
    {
        var trimmedEmail = email.Trim().ToLowerInvariant();
        var user = await _userRepository.GetByEmailAsync(trimmedEmail);

        if (user == null || !user.IsEmailVerified)
            return;

        var newOtp = await _otpService.IssueOtpAsync(user.Id!, OtpPurpose.ResetPassword, enforceCooldown: true);
        var emailBody = EmailTemplates.GenerateResetPasswordEmail(user.Username, newOtp);
        try
        {
            await _emailSender.SendEmailAsync(user.Email, "[THE EMPTY ROOM] Gửi Lại Mã Đặt Lại Mật Khẩu", emailBody);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to resend reset password OTP email for {Email}.", user.Email);
            LogDevelopmentOtpOnly(user.Username, OtpPurpose.ResetPassword, newOtp);
        }
    }

    private void LogDevelopmentOtpOnly(string username, string purpose, string otp)
    {
        if (_hostEnvironment.IsDevelopment())
        {
            _logger.LogDebug("[DEV_ONLY] OTP for user '{Username}' ({Purpose}): {Otp}", username, purpose, otp);
        }
    }
}
