using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface IAuthService
{
    Task<User> RegisterAsync(string username, string email, string password);
    Task<(User User, string Token)> LoginAsync(string usernameOrEmail, string password, string? platform = null, string? deviceId = null);
    Task<string> RequestSessionTakeoverOtpAsync(string usernameOrEmail, string password, string? platform = "game");
    Task<(User User, string Token)> ConfirmSessionTakeoverAsync(string usernameOrEmail, string password, string otpCode, string? platform = "game", string? deviceId = null);
    Task GenerateAndSendOtpAsync(string email);
    Task<bool> VerifyOtpAsync(string email, string otp);
    Task ResetPasswordAsync(string email, string otpOrToken, string newPassword);

    Task<(User? User, string? Token, string? ResetToken)> ProcessVerifyOtpAsync(string email, string otpCode, string? purpose, string? platform = null);
    Task ResendVerificationOtpAsync(string email);
    Task ResendForgotPasswordOtpAsync(string email);
}
