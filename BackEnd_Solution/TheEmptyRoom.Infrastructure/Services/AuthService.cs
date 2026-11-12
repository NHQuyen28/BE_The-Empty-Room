using System.Security.Cryptography;
using MongoDB.Driver;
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
            Email = trimmedEmail,
            Password = hashedPassword,
            CreatedAt = DateTime.UtcNow,
            IsEmailVerified = false,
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

        string body = $@"
<html>
<body style='font-family: Arial, sans-serif; color: #333; padding: 20px;'>
    <h2>Welcome to The Empty Room!</h2>
    <p>Hello, I'm Yiunny</p>
    <p>Your email verification code is: <strong style='font-size: 24px; color: #28a745;'>{otp}</strong></p>
    <p>This code will expire in 10 minutes.</p>
    <p>If you did not request this registration, please safely ignore this email.</p>
    <br/>
    <p>Best regards,<br/><strong>The Empty Room Team</strong></p>
</body>
</html>";

        try
        {
            await _emailSender.SendEmailAsync(createdUser.Email, "Verify Your Account", body);
        }
        catch (Exception)
        {
            // Roll back user registration if email sending fails so the account does not get stuck in unverified limbo
            if (!string.IsNullOrEmpty(createdUser.Id))
            {
                await _userRepository.DeleteAsync(createdUser.Id);
            }
            throw new InvalidOperationException("Failed to send verification email. Please check your email configuration and try registering again.");
        }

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

        if (!user.IsEmailVerified)
        {
            throw new UnauthorizedAccessException("Please verify your email before logging in.");
        }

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

        string body = $@"
<html>
<body style='font-family: Arial, sans-serif; color: #333; padding: 20px;'>
    <h2>Welcome to The Empty Room!</h2>
    <p>Hello, I'm Yiunny</p>
    <p>Your reset password code is: <strong style='font-size: 24px; color: #28a745;'>{otp}</strong></p>
    <p>This code will expire in 10 minutes.</p>
    <p>If you did not request this code, please safely ignore this email.</p>
    <br/>
    <p>Best regards,<br/><strong>The Empty Room Team</strong></p>
</body>
</html>";
        await _emailSender.SendEmailAsync(user.Email, "Password Reset Code", body);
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

    public async Task ResetPasswordAsync(string email, string otp, string newPassword)
    {
        var trimmedEmail = email.Trim().ToLowerInvariant();
        if (!await VerifyOtpAsync(trimmedEmail, otp))
        {
            throw new InvalidOperationException("Invalid or expired OTP.");
        }

        var user = await _userRepository.GetByEmailAsync(trimmedEmail);
        if (user == null)
        {
            throw new InvalidOperationException("User not found.");
        }

        user.Password = PasswordHasher.HashPassword(newPassword);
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
            return; // Prevent user enumeration

        if (user.IsEmailVerified)
            return;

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

        var emailBody = $"Your new verification code is: {newOtp}. It will expire in 10 minutes.";
        await _emailSender.SendEmailAsync(user.Email, "Resend Verification Code", emailBody);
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

        var emailBody = $"Your new password reset code is: {newOtp}. It will expire in 10 minutes.";
        await _emailSender.SendEmailAsync(user.Email, "Resend Password Reset Code", emailBody);
    }
}
