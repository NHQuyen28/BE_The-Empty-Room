using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface IAuthService
{
    Task<User> RegisterAsync(string username, string email, string password);
    Task<(User User, string Token)> LoginAsync(string usernameOrEmail, string password, string? platform = null);
    Task GenerateAndSendOtpAsync(string email);
    Task<bool> VerifyOtpAsync(string email, string otp);
    Task ResetPasswordAsync(string email, string otpOrToken, string newPassword);

    [Obsolete("Use /api/auth/verify-otp instead")]
    Task<bool> VerifyEmailAsync(string email, string otp);

    Task<(User? User, string? Token, string? ResetToken)> ProcessVerifyOtpAsync(string email, string otpCode, string? purpose, string? platform = null);
    Task ResendVerificationOtpAsync(string email);
    Task ResendForgotPasswordOtpAsync(string email);
}
