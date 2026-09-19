using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface IAuthService
{
    Task<User> RegisterAsync(string username, string email, string password);
    Task<(User User, string Token)> LoginAsync(string usernameOrEmail, string password);
    Task GenerateAndSendOtpAsync(string email);
    Task<bool> VerifyOtpAsync(string email, string otp);
    Task ResetPasswordAsync(string email, string otp, string newPassword);

    Task<bool> VerifyEmailAsync(string email, string otp);
    Task ResendVerificationOtpAsync(string email);
    Task ResendForgotPasswordOtpAsync(string email);

}
