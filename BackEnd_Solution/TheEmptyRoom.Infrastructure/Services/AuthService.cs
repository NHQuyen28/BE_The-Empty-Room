using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;
using TheEmptyRoom.Infrastructure.Ultilities;
using static System.Net.WebRequestMethods;

namespace TheEmptyRoom.Infrastructure.Services;

public class AuthService : IAuthService
{
    private readonly IUserRepository _userRepository;
    private readonly JwtTokenGenerator _jwtTokenGenerator;
    private readonly EmailSender _emailSender;

    public AuthService(IUserRepository userRepository, JwtTokenGenerator jwtTokenGenerator, EmailSender emailSender)
    {
        _userRepository = userRepository;
        _jwtTokenGenerator = jwtTokenGenerator;
        _emailSender = emailSender;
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
        string otp = new Random().Next(100000, 999999).ToString();
        var newUser = new User
        {
            Username = trimmedUsername,
            Email = trimmedEmail,
            Password = hashedPassword,
            CreatedAt = DateTime.UtcNow,
            IsEmailVerified = false,
            VerificationOTP = otp,
            VerificationOTPExpiryTime = DateTime.UtcNow.AddMinutes(10)
        };

        try
        {
            var createdUser = await _userRepository.CreateAsync(newUser);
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

            await _emailSender.SendEmailAsync(createdUser.Email, "Verify Your Account", body);

            return createdUser;
        }
        catch (MongoWriteException ex) when (ex.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            throw new InvalidOperationException("A user with this username or email already exists.", ex);
        }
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
        var user = await _userRepository.GetByEmailAsync(email.Trim().ToLowerInvariant());
        if (user == null) throw new UnauthorizedAccessException("Email not found.");
        //6-digit OTP generation, 5 mins
        string otp = new Random().Next(100000, 999999).ToString();
        user.ResetPasswordOTP = otp;
        user.OTPExpiryTime = DateTime.UtcNow.AddMinutes(5);
        await _userRepository.UpdateAsync(user);

        string body = $@"
<html>
<body style='font-family: Arial, sans-serif; color: #333; padding: 20px;'>
    <h2>Welcome to The Empty Room!</h2>
    <p>Hello, I'm Yiunny</p>
    <p>Your reset password code is: <strong style='font-size: 24px; color: #28a745;'>{otp}</strong></p>
    <p>This code will expire in 5 minutes.</p>
    <p>If you did not request this registration, please safely ignore this email.</p>
    <br/>
    <p>Best regards,<br/><strong>The Empty Room Team</strong></p>
</body>
</html>";
        await _emailSender.SendEmailAsync(user.Email, "Password Reset Code", body);
    }

    public async Task<bool> VerifyOtpAsync(string email, string otp)
    {
        var user = await _userRepository.GetByEmailAsync(email.Trim().ToLowerInvariant());
        if (user == null || user.ResetPasswordOTP != otp.Trim()) return false;

        if (user.OTPExpiryTime < DateTime.UtcNow) return false;

        return true;
    }

    public async Task ResetPasswordAsync(string email, string otp, string newPassword)
    {
        if (!await VerifyOtpAsync(email, otp))
        {
            throw new InvalidOperationException("Invalid or expired OTP.");
        }

        var user = await _userRepository.GetByEmailAsync(email.Trim().ToLowerInvariant());

        user!.Password = PasswordHasher.HashPassword(newPassword);
        user.ResetPasswordOTP = null;
        user.OTPExpiryTime = null;

        await _userRepository.UpdateAsync(user);
    }

    public async Task<bool> VerifyEmailAsync(string email, string otp)
    {
        var user = await _userRepository.GetByEmailAsync(email.Trim().ToLowerInvariant());
        if (user == null || user.VerificationOTP != otp.Trim()) return false;

        if (user.VerificationOTPExpiryTime < DateTime.UtcNow) return false;

        user.IsEmailVerified = true;
        user.VerificationOTP = null;
        user.VerificationOTPExpiryTime = null;
        await _userRepository.UpdateAsync(user);

        return true;
    }
    public async Task ResendVerificationOtpAsync(string email)
    {
        var user = await _userRepository.GetByEmailAsync(email);
        if (user == null)
            throw new InvalidOperationException("User not found.");

        if (user.IsEmailVerified)
            throw new InvalidOperationException("Email is already verified.");

        if (user.LastVerificationOTPSentAt.HasValue && (DateTime.UtcNow - user.LastVerificationOTPSentAt.Value).TotalSeconds < 60)
        {
            throw new InvalidOperationException("Please wait 60 seconds before requesting a new OTP.");
        }

        
        var newOtp = new Random().Next(100000, 999999).ToString();

        user.VerificationOTP = newOtp;
        user.VerificationOTPExpiryTime = DateTime.UtcNow.AddMinutes(10);
        user.LastVerificationOTPSentAt = DateTime.UtcNow;

        await _userRepository.UpdateAsync(user);

        var emailBody = $"Your new verification code is: {newOtp}. It will expire in 10 minutes.";
        await _emailSender.SendEmailAsync(user.Email, "Resend Verification Code", emailBody);
    }

    public async Task ResendForgotPasswordOtpAsync(string email)
    {
        var user = await _userRepository.GetByEmailAsync(email);

        if (user == null || !user.IsEmailVerified)
            return;

        if (user.LastResetPasswordOTPSentAt.HasValue && (DateTime.UtcNow - user.LastResetPasswordOTPSentAt.Value).TotalSeconds < 60)
        {
            throw new InvalidOperationException("Please wait 60 seconds before requesting a new OTP.");
        }

        var newOtp = new Random().Next(100000, 999999).ToString();

        user.ResetPasswordOTP = newOtp;
        user.OTPExpiryTime = DateTime.UtcNow.AddMinutes(10);
        user.LastResetPasswordOTPSentAt = DateTime.UtcNow;

        await _userRepository.UpdateAsync(user);

        var emailBody = $"Your new password reset code is: {newOtp}. It will expire in 10 minutes.";
        await _emailSender.SendEmailAsync(user.Email, "Resend Password Reset Code", emailBody);
    }

}
