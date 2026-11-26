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
    private readonly IUserRepository _userRepository;
    private readonly JwtTokenGenerator _jwtTokenGenerator;
    private readonly EmailSender _emailSender;

    public AuthService(IUserRepository userRepository, JwtTokenGenerator jwtTokenGenerator, EmailSender emailSender)
    {
        _userRepository = userRepository;
        _jwtTokenGenerator = jwtTokenGenerator;
        _emailSender = emailSender;
    }

    private static string GenerateSecureOtp()
    {
        return RandomNumberGenerator.GetInt32(100000, 1000000).ToString("D6");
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
        string otp = GenerateSecureOtp();
        var newUser = new User
        {
            Username = trimmedUsername,
            DisplayName = trimmedUsername,
            Email = trimmedEmail,
            Password = hashedPassword,
            Role = "user",
            Status = "PENDING",
            IsEmailVerified = false,
            OwnedItemKeys = new List<string>(),
            TotalSpent = 0,
            OrderCount = 0,
            CreatedAt = DateTime.UtcNow,
            VerificationOTP = otp,
            VerificationOTPExpiryTime = DateTime.UtcNow.AddMinutes(10),
            VerificationAttempts = 0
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

    public async Task<(User User, string Token)> LoginAsync(string usernameOrEmail, string password)
    {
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
            // Tự động gia hạn và gửi lại OTP nếu mã cũ đã hết hạn hoặc chưa có
            if (string.IsNullOrWhiteSpace(user.VerificationOTP) || user.VerificationOTPExpiryTime < DateTime.UtcNow)
            {
                var newOtp = GenerateSecureOtp();
                user.VerificationOTP = newOtp;
                user.VerificationOTPExpiryTime = DateTime.UtcNow.AddMinutes(10);
                user.VerificationAttempts = 0;
                await _userRepository.UpdateAsync(user);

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

        // Update last login
        user.LastLogin = DateTime.UtcNow;
        await _userRepository.UpdateAsync(user);

        var token = _jwtTokenGenerator.GenerateToken(user);
        return (user, token);
    }

    public async Task GenerateAndSendOtpAsync(string email)
    {
        var trimmedEmail = email.Trim().ToLowerInvariant();
        var user = await _userRepository.GetByEmailAsync(trimmedEmail);
        
        // Prevent user enumeration and only send to verified accounts
        if (user == null || !user.IsEmailVerified) return;

        if (user.LastResetPasswordOTPSentAt.HasValue && (DateTime.UtcNow - user.LastResetPasswordOTPSentAt.Value).TotalSeconds < 60)
        {
            throw new InvalidOperationException("Please wait 60 seconds before requesting a new OTP.");
        }

        string otp = GenerateSecureOtp();
        user.ResetPasswordOTP = otp;
        user.OTPExpiryTime = DateTime.UtcNow.AddMinutes(10);
        user.LastResetPasswordOTPSentAt = DateTime.UtcNow;
        user.ResetPasswordAttempts = 0;
        await _userRepository.UpdateAsync(user);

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

        // Brute-force protection: invalidate code if maximum attempts exceeded
        if (user.ResetPasswordAttempts >= MaxOtpAttempts)
        {
            user.ResetPasswordOTP = null;
            user.OTPExpiryTime = null;
            user.ResetPasswordAttempts = 0;
            await _userRepository.UpdateAsync(user);
            return false;
        }

        if (user.OTPExpiryTime < DateTime.UtcNow || string.IsNullOrWhiteSpace(user.ResetPasswordOTP))
            return false;

        if (!string.Equals(user.ResetPasswordOTP, otp.Trim(), StringComparison.Ordinal))
        {
            user.ResetPasswordAttempts++;
            await _userRepository.UpdateAsync(user);
            return false;
        }

        return true;
    }

    public async Task<(User? User, string? Token, string? ResetToken)> ProcessVerifyOtpAsync(string email, string otpCode, string? purpose)
    {
        var trimmedEmail = email.Trim().ToLowerInvariant();
        var user = await _userRepository.GetByEmailAsync(trimmedEmail);
        if (user == null)
        {
            throw new InvalidOperationException("User not found.");
        }

        var isReset = string.Equals(purpose, "reset_password", StringComparison.OrdinalIgnoreCase);

        if (isReset)
        {
            // Verify reset password OTP
            if (user.ResetPasswordAttempts >= MaxOtpAttempts)
            {
                user.ResetPasswordOTP = null;
                user.OTPExpiryTime = null;
                user.ResetPasswordAttempts = 0;
                await _userRepository.UpdateAsync(user);
                throw new InvalidOperationException("Too many failed attempts. Please request a new OTP.");
            }

            if (user.OTPExpiryTime < DateTime.UtcNow || string.IsNullOrWhiteSpace(user.ResetPasswordOTP))
            {
                throw new InvalidOperationException("OTP has expired or is invalid. Please request a new OTP.");
            }

            if (!string.Equals(user.ResetPasswordOTP, otpCode.Trim(), StringComparison.Ordinal))
            {
                user.ResetPasswordAttempts++;
                await _userRepository.UpdateAsync(user);
                throw new InvalidOperationException("Invalid OTP code.");
            }

            // Issue a 10-minute secure resetToken
            var resetToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
            user.ResetToken = resetToken;
            user.ResetTokenExpiry = DateTime.UtcNow.AddMinutes(10);
            user.ResetPasswordOTP = null;
            user.OTPExpiryTime = null;
            user.ResetPasswordAttempts = 0;
            await _userRepository.UpdateAsync(user);

            return (null, null, resetToken);
        }
        else
        {
            // Purpose: register / verify-email
            if (user.VerificationAttempts >= MaxOtpAttempts)
            {
                user.VerificationOTP = null;
                user.VerificationOTPExpiryTime = null;
                user.VerificationAttempts = 0;
                await _userRepository.UpdateAsync(user);
                throw new InvalidOperationException("Too many failed attempts. Please request a new OTP.");
            }

            if (user.VerificationOTPExpiryTime < DateTime.UtcNow || string.IsNullOrWhiteSpace(user.VerificationOTP))
            {
                throw new InvalidOperationException("Verification code has expired. Please request a new code.");
            }

            if (!string.Equals(user.VerificationOTP, otpCode.Trim(), StringComparison.Ordinal))
            {
                user.VerificationAttempts++;
                await _userRepository.UpdateAsync(user);
                throw new InvalidOperationException("Invalid verification code.");
            }

            user.IsEmailVerified = true;
            user.Status = "ACTIVE";
            user.VerificationOTP = null;
            user.VerificationOTPExpiryTime = null;
            user.VerificationAttempts = 0;
            user.LastLogin = DateTime.UtcNow;
            await _userRepository.UpdateAsync(user);

            var token = _jwtTokenGenerator.GenerateToken(user);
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

        // 1. Check if matching valid resetToken
        bool isValidResetToken = !string.IsNullOrWhiteSpace(user.ResetToken)
            && string.Equals(user.ResetToken, trimmedKey, StringComparison.Ordinal)
            && user.ResetTokenExpiry.HasValue
            && user.ResetTokenExpiry.Value > DateTime.UtcNow;

        // 2. Check fallback OTP if client sent otpCode directly
        bool isValidOtp = !string.IsNullOrWhiteSpace(user.ResetPasswordOTP)
            && string.Equals(user.ResetPasswordOTP, trimmedKey, StringComparison.Ordinal)
            && user.OTPExpiryTime.HasValue
            && user.OTPExpiryTime.Value > DateTime.UtcNow;

        if (!isValidResetToken && !isValidOtp)
        {
            throw new InvalidOperationException("Invalid or expired reset token/OTP. Please request a new password reset.");
        }

        user.Password = PasswordHasher.HashPassword(newPassword);
        user.ResetToken = null;
        user.ResetTokenExpiry = null;
        user.ResetPasswordOTP = null;
        user.OTPExpiryTime = null;
        user.ResetPasswordAttempts = 0;

        await _userRepository.UpdateAsync(user);
    }

    public async Task<bool> VerifyEmailAsync(string email, string otp)
    {
        var trimmedEmail = email.Trim().ToLowerInvariant();
        var user = await _userRepository.GetByEmailAsync(trimmedEmail);
        if (user == null) return false;

        // Brute-force protection: invalidate code if maximum attempts exceeded
        if (user.VerificationAttempts >= MaxOtpAttempts)
        {
            user.VerificationOTP = null;
            user.VerificationOTPExpiryTime = null;
            user.VerificationAttempts = 0;
            await _userRepository.UpdateAsync(user);
            return false;
        }

        if (user.VerificationOTPExpiryTime < DateTime.UtcNow || string.IsNullOrWhiteSpace(user.VerificationOTP))
            return false;

        if (!string.Equals(user.VerificationOTP, otp.Trim(), StringComparison.Ordinal))
        {
            user.VerificationAttempts++;
            await _userRepository.UpdateAsync(user);
            return false;
        }

        user.IsEmailVerified = true;
        user.Status = "ACTIVE";
        user.VerificationOTP = null;
        user.VerificationOTPExpiryTime = null;
        user.VerificationAttempts = 0;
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

        if (user.LastVerificationOTPSentAt.HasValue && (DateTime.UtcNow - user.LastVerificationOTPSentAt.Value).TotalSeconds < 60)
        {
            throw new InvalidOperationException("Please wait 60 seconds before requesting a new OTP.");
        }

        var newOtp = GenerateSecureOtp();

        user.VerificationOTP = newOtp;
        user.VerificationOTPExpiryTime = DateTime.UtcNow.AddMinutes(10);
        user.LastVerificationOTPSentAt = DateTime.UtcNow;
        user.VerificationAttempts = 0;

        await _userRepository.UpdateAsync(user);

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

        if (user.LastResetPasswordOTPSentAt.HasValue && (DateTime.UtcNow - user.LastResetPasswordOTPSentAt.Value).TotalSeconds < 60)
        {
            throw new InvalidOperationException("Please wait 60 seconds before requesting a new OTP.");
        }

        var newOtp = GenerateSecureOtp();

        user.ResetPasswordOTP = newOtp;
        user.OTPExpiryTime = DateTime.UtcNow.AddMinutes(10);
        user.LastResetPasswordOTPSentAt = DateTime.UtcNow;
        user.ResetPasswordAttempts = 0;

        await _userRepository.UpdateAsync(user);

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
}
