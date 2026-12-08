using System.Security.Cryptography;
using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Exceptions;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;
using TheEmptyRoom.Infrastructure.Ultilities;

namespace TheEmptyRoom.Infrastructure.Services;

public class AuthService : IAuthService
{
    private const int MaxOtpAttempts = 5;
    private static readonly TimeSpan OtpTtl = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan OtpResendCooldown = TimeSpan.FromSeconds(60);

    private readonly IUserRepository _userRepository;
    private readonly IOtpTokenRepository _otpTokenRepository;
    private readonly JwtTokenGenerator _jwtTokenGenerator;
    private readonly EmailSender _emailSender;

    public AuthService(
        IUserRepository userRepository,
        IOtpTokenRepository otpTokenRepository,
        JwtTokenGenerator jwtTokenGenerator,
        EmailSender emailSender)
    {
        _userRepository = userRepository;
        _otpTokenRepository = otpTokenRepository;
        _jwtTokenGenerator = jwtTokenGenerator;
        _emailSender = emailSender;
    }

    private static string GenerateSecureOtp()
    {
        return RandomNumberGenerator.GetInt32(100000, 1000000).ToString("D6");
    }

    private async Task<string> IssueOtpAsync(string userId, string purpose, bool enforceCooldown = false)
    {
        var now = DateTime.UtcNow;
        if (enforceCooldown)
        {
            var existing = await _otpTokenRepository.GetAsync(userId, purpose);
            if (existing != null && (now - existing.LastSentAt) < OtpResendCooldown)
            {
                throw new InvalidOperationException("Please wait 60 seconds before requesting a new OTP.");
            }
        }

        var code = GenerateSecureOtp();
        await _otpTokenRepository.UpsertAsync(new OtpToken
        {
            UserId = userId,
            Purpose = purpose,
            Code = code,
            Attempts = 0,
            LastSentAt = now,
            ExpiresAt = now.Add(OtpTtl),
            CreatedAt = now
        });

        return code;
    }

    private async Task<bool> ValidateOtpBooleanAsync(string userId, string purpose, string inputCode, bool deleteOnSuccess)
    {
        var tokenDoc = await _otpTokenRepository.GetAsync(userId, purpose);
        if (tokenDoc == null) return false;

        if (tokenDoc.Attempts >= MaxOtpAttempts)
        {
            await _otpTokenRepository.DeleteAsync(userId, purpose);
            return false;
        }

        if (tokenDoc.ExpiresAt < DateTime.UtcNow || string.IsNullOrWhiteSpace(tokenDoc.Code))
            return false;

        if (!string.Equals(tokenDoc.Code, inputCode.Trim(), StringComparison.Ordinal))
        {
            await _otpTokenRepository.IncrementAttemptsAsync(userId, purpose);
            return false;
        }

        if (deleteOnSuccess)
        {
            await _otpTokenRepository.DeleteAsync(userId, purpose);
        }

        return true;
    }

    private async Task ValidateOtpOrThrowAsync(
        string userId,
        string purpose,
        string inputCode,
        string expiredMessage,
        string invalidMessage)
    {
        var tokenDoc = await _otpTokenRepository.GetAsync(userId, purpose);

        if (tokenDoc != null && tokenDoc.Attempts >= MaxOtpAttempts)
        {
            await _otpTokenRepository.DeleteAsync(userId, purpose);
            throw new InvalidOperationException("Too many failed attempts. Please request a new OTP.");
        }

        if (tokenDoc == null || tokenDoc.ExpiresAt < DateTime.UtcNow || string.IsNullOrWhiteSpace(tokenDoc.Code))
        {
            throw new InvalidOperationException(expiredMessage);
        }

        if (!string.Equals(tokenDoc.Code, inputCode.Trim(), StringComparison.Ordinal))
        {
            await _otpTokenRepository.IncrementAttemptsAsync(userId, purpose);
            throw new InvalidOperationException(invalidMessage);
        }

        await _otpTokenRepository.DeleteAsync(userId, purpose);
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

        var otp = await IssueOtpAsync(createdUser.Id!, OtpPurpose.EmailVerification);
        string body = EmailTemplates.GenerateVerifyAccountEmail(createdUser.Username, otp);

        // Gửi email không đồng bộ trong nền (background) để response HTTP trả về ngay tức thì (<100ms)
        _ = Task.Run(async () =>
        {
            try
            {
                await _emailSender.SendEmailAsync(createdUser.Email, "[THE EMPTY ROOM] Mã Xác Thực Kích Hoạt Tài Khoản", body);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[EMAIL_ERROR] Failed to send email to {createdUser.Email}: {ex.Message}");
                Console.WriteLine($"[AUTH_OTP_FALLBACK] OTP code for '{createdUser.Username}' is: [{otp}]");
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

        // Ban check: If user is banned, prevent login and throw UserBannedException
        if (string.Equals(user.Status, "BANNED", StringComparison.OrdinalIgnoreCase))
        {
            var durationText = user.BanInfo?.DurationText ?? "Tạm thời";
            var reason = user.BanInfo?.Reason ?? "Vi phạm quy định hệ thống";
            throw new UserBannedException(user.BanInfo, $"Tài khoản của bạn đã bị khóa ({durationText}). Lý do: {reason}.");
        }

        if (!user.IsEmailVerified)
        {
            var existingOtp = await _otpTokenRepository.GetAsync(user.Id!, OtpPurpose.EmailVerification);
            if (existingOtp == null || string.IsNullOrWhiteSpace(existingOtp.Code) || existingOtp.ExpiresAt < DateTime.UtcNow)
            {
                var newOtp = await IssueOtpAsync(user.Id!, OtpPurpose.EmailVerification);
                var emailBody = EmailTemplates.GenerateVerifyAccountEmail(user.Username, newOtp);
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await _emailSender.SendEmailAsync(user.Email, "[THE EMPTY ROOM] Mã Xác Thực Kích Hoạt Tài Khoản", emailBody);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[EMAIL_ERROR] Failed sending unverified login OTP to {user.Email}: {ex.Message}");
                    }
                });
            }

            throw new AccountNotVerifiedException(user.Email, user.Username, "Tài khoản chưa được kích hoạt. Vui lòng xác thực mã OTP gửi về email.");
        }

        // Atomically check and set online flag + active session ID for the requested platform
        var now = DateTime.UtcNow;
        var sessionId = Guid.NewGuid().ToString();
        var acquired = await _userRepository.TrySetOnlineAsync(user.Id!, normalizedPlatform, now, sessionId);
        if (!acquired)
        {
            throw new AccountAlreadyOnlineException(normalizedPlatform);
        }

        user.LastLogin = now;
        if (normalizedPlatform == LoginPlatform.Game)
        {
            user.IsGameOnline = true;
            user.GameLastSeenAt = now;
            user.ActiveGameSessionId = sessionId;
        }
        else
        {
            user.IsWebOnline = true;
            user.WebLastSeenAt = now;
            user.ActiveWebSessionId = sessionId;
        }

        await _userRepository.EnsureUserHasDefaultSkinAsync(user);

        var token = _jwtTokenGenerator.GenerateToken(user, normalizedPlatform, sessionId);
        return (user, token);
    }

    public async Task LogoutAsync(string userId, string? platform = null, string? sessionId = null)
    {
        var normalizedPlatform = LoginPlatform.Normalize(platform);
        await _userRepository.SetOfflineAsync(userId, normalizedPlatform, sessionId);
    }

    public async Task<bool> HeartbeatAsync(string userId, string? platform = null, string? sessionId = null)
    {
        var normalizedPlatform = LoginPlatform.Normalize(platform);
        return await _userRepository.UpdateHeartbeatAsync(userId, normalizedPlatform, sessionId, DateTime.UtcNow);
    }

    public async Task GenerateAndSendOtpAsync(string email)
    {
        var trimmedEmail = email.Trim().ToLowerInvariant();
        var user = await _userRepository.GetByEmailAsync(trimmedEmail);

        // Prevent user enumeration and only send to verified accounts
        if (user == null || !user.IsEmailVerified) return;

        var otp = await IssueOtpAsync(user.Id!, OtpPurpose.ResetPassword, enforceCooldown: true);
        string body = EmailTemplates.GenerateResetPasswordEmail(user.Username, otp);
        try
        {
            await _emailSender.SendEmailAsync(user.Email, "[THE EMPTY ROOM] Mã Xác Thực Đặt Lại Mật Khẩu", body);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[EMAIL_WARNING] Failed to send reset password email to {user.Email}: {ex.Message}. Reset OTP fallback: [{otp}]");
        }
    }

    public async Task<bool> VerifyOtpAsync(string email, string otp)
    {
        var trimmedEmail = email.Trim().ToLowerInvariant();
        var user = await _userRepository.GetByEmailAsync(trimmedEmail);
        if (user == null) return false;

        return await ValidateOtpBooleanAsync(user.Id!, OtpPurpose.ResetPassword, otp, deleteOnSuccess: false);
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
            await ValidateOtpOrThrowAsync(
                user.Id!,
                OtpPurpose.ResetPassword,
                otpCode,
                "OTP has expired or is invalid. Please request a new OTP.",
                "Invalid OTP code.");

            // Issue a 10-minute secure resetToken in OtpTokens
            var resetToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
            var now = DateTime.UtcNow;
            await _otpTokenRepository.UpsertAsync(new OtpToken
            {
                UserId = user.Id!,
                Purpose = OtpPurpose.PasswordResetToken,
                Code = resetToken,
                Attempts = 0,
                LastSentAt = now,
                ExpiresAt = now.Add(OtpTtl),
                CreatedAt = now
            });

            return (null, null, resetToken);
        }
        else
        {
            await ValidateOtpOrThrowAsync(
                user.Id!,
                OtpPurpose.EmailVerification,
                otpCode,
                "Verification code has expired. Please request a new code.",
                "Invalid verification code.");

            user.IsEmailVerified = true;
            user.Status = "ACTIVE";
            user.LastLogin = DateTime.UtcNow;
            var sessionId = Guid.NewGuid().ToString();
            if (normalizedPlatform == LoginPlatform.Game)
            {
                user.IsGameOnline = true;
                user.GameLastSeenAt = user.LastLogin;
                user.ActiveGameSessionId = sessionId;
            }
            else
            {
                user.IsWebOnline = true;
                user.WebLastSeenAt = user.LastLogin;
                user.ActiveWebSessionId = sessionId;
            }
            user.OwnedItemKeys ??= new List<string>();
            if (!user.OwnedItemKeys.Any(k => string.Equals(k, DefaultSkins.DefaultCharacterId, StringComparison.OrdinalIgnoreCase)))
            {
                user.OwnedItemKeys.Add(DefaultSkins.DefaultCharacterId);
            }
            await _userRepository.UpdateAsync(user);

            var token = _jwtTokenGenerator.GenerateToken(user, normalizedPlatform, sessionId);
            return (user, token, null);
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

        var trimmedKey = otpOrToken.Trim();
        var now = DateTime.UtcNow;

        // 1. Check if matching valid resetToken
        var resetTokenDoc = await _otpTokenRepository.GetAsync(user.Id!, OtpPurpose.PasswordResetToken);
        bool isValidResetToken = resetTokenDoc != null
            && !string.IsNullOrWhiteSpace(resetTokenDoc.Code)
            && string.Equals(resetTokenDoc.Code, trimmedKey, StringComparison.Ordinal)
            && resetTokenDoc.ExpiresAt > now;

        // 2. Check fallback OTP if client sent otpCode directly
        var otpDoc = await _otpTokenRepository.GetAsync(user.Id!, OtpPurpose.ResetPassword);
        bool isValidOtp = otpDoc != null
            && !string.IsNullOrWhiteSpace(otpDoc.Code)
            && string.Equals(otpDoc.Code, trimmedKey, StringComparison.Ordinal)
            && otpDoc.ExpiresAt > now;

        if (!isValidResetToken && !isValidOtp)
        {
            throw new InvalidOperationException("Invalid or expired reset token/OTP. Please request a new password reset.");
        }

        user.Password = PasswordHasher.HashPassword(newPassword);
        await _userRepository.UpdateAsync(user);

        await _otpTokenRepository.DeleteAsync(user.Id!, OtpPurpose.PasswordResetToken);
        await _otpTokenRepository.DeleteAsync(user.Id!, OtpPurpose.ResetPassword);
    }

    public async Task<bool> VerifyEmailAsync(string email, string otp)
    {
        var trimmedEmail = email.Trim().ToLowerInvariant();
        var user = await _userRepository.GetByEmailAsync(trimmedEmail);
        if (user == null) return false;

        var isValid = await ValidateOtpBooleanAsync(user.Id!, OtpPurpose.EmailVerification, otp, deleteOnSuccess: true);
        if (!isValid) return false;

        user.IsEmailVerified = true;
        user.Status = "ACTIVE";
        await _userRepository.UpdateAsync(user);

        return true;
    }

    public async Task ResendVerificationOtpAsync(string email)
    {
        var trimmedEmail = email.Trim().ToLowerInvariant();
        var user = await _userRepository.GetByEmailAsync(trimmedEmail);
        if (user == null)
        {
            Console.WriteLine($"[AUTH_RESEND_OTP] Resend skipped: User with email '{trimmedEmail}' not found in database.");
            return; // Prevent user enumeration
        }

        if (user.IsEmailVerified)
        {
            Console.WriteLine($"[AUTH_RESEND_OTP] Resend skipped: Account '{user.Username}' ({trimmedEmail}) is already verified.");
            return;
        }

        var newOtp = await IssueOtpAsync(user.Id!, OtpPurpose.EmailVerification, enforceCooldown: true);
        var emailBody = EmailTemplates.GenerateVerifyAccountEmail(user.Username, newOtp);
        try
        {
            await _emailSender.SendEmailAsync(user.Email, "[THE EMPTY ROOM] Gửi Lại Mã Xác Thực Kích Hoạt", emailBody);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[EMAIL_WARNING] Failed to send resend email to {user.Email}: {ex.Message}. Resend OTP fallback: [{newOtp}]");
        }
    }

    public async Task ResendForgotPasswordOtpAsync(string email)
    {
        var trimmedEmail = email.Trim().ToLowerInvariant();
        var user = await _userRepository.GetByEmailAsync(trimmedEmail);

        if (user == null || !user.IsEmailVerified)
            return;

        var newOtp = await IssueOtpAsync(user.Id!, OtpPurpose.ResetPassword, enforceCooldown: true);
        var emailBody = EmailTemplates.GenerateResetPasswordEmail(user.Username, newOtp);
        try
        {
            await _emailSender.SendEmailAsync(user.Email, "[THE EMPTY ROOM] Gửi Lại Mã Đặt Lại Mật Khẩu", emailBody);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[EMAIL_WARNING] Failed to send resend reset email to {user.Email}: {ex.Message}. Resend OTP fallback: [{newOtp}]");
        }
    }

    public async Task<User> UpdateProfileAsync(string userId, string? displayName, string? bio)
    {
        var user = await _userRepository.GetByIdAsync(userId);
        if (user == null)
        {
            throw new InvalidOperationException("User not found.");
        }

        if (displayName != null)
        {
            user.DisplayName = displayName.Trim();
        }

        if (bio != null)
        {
            user.Bio = bio.Trim();
        }

        await _userRepository.UpdateAsync(user);
        return user;
    }

    public async Task ChangePasswordAsync(string userId, string currentPassword, string newPassword)
    {
        var user = await _userRepository.GetByIdAsync(userId);
        if (user == null)
        {
            throw new InvalidOperationException("User not found.");
        }

        if (!PasswordHasher.VerifyPassword(currentPassword, user.Password))
        {
            throw new InvalidOperationException("Mật khẩu hiện tại không chính xác.");
        }

        if (PasswordHasher.VerifyPassword(newPassword, user.Password))
        {
            throw new InvalidOperationException("Mật khẩu mới không được trùng với mật khẩu cũ.");
        }

        user.Password = PasswordHasher.HashPassword(newPassword);
        await _userRepository.UpdateAsync(user);
    }

    public async Task<(User User, string Token)> IssueWebSessionAsync(string userId)
    {
        var user = await _userRepository.GetByIdAsync(userId);
        if (user == null)
        {
            throw new UnauthorizedAccessException("User not found.");
        }

        if (string.Equals(user.Status, "BANNED", StringComparison.OrdinalIgnoreCase))
        {
            var durationText = user.BanInfo?.DurationText ?? "Tạm thời";
            var reason = user.BanInfo?.Reason ?? "Vi phạm quy định hệ thống";
            throw new UserBannedException(user.BanInfo, $"Tài khoản của bạn đã bị khóa ({durationText}). Lý do: {reason}.");
        }

        if (!user.IsEmailVerified)
        {
            throw new AccountNotVerifiedException(user.Email, user.Username, "Tài khoản chưa được kích hoạt.");
        }

        // Replace any existing web session because this is an explicit SSO handoff from the authenticated game client.
        var now = DateTime.UtcNow;
        var sessionId = Guid.NewGuid().ToString();
        await _userRepository.ForceSetOnlineAsync(user.Id!, LoginPlatform.Web, now, sessionId);

        user.LastLogin = now;
        user.IsWebOnline = true;
        user.WebLastSeenAt = now;
        user.ActiveWebSessionId = sessionId;

        await _userRepository.EnsureUserHasDefaultSkinAsync(user);

        var token = _jwtTokenGenerator.GenerateToken(user, LoginPlatform.Web, sessionId);
        return (user, token);
    }
}
