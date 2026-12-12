namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface IOtpService
{
    Task<string> IssueOtpAsync(string userId, string purpose, bool enforceCooldown = false);
    Task<string> IssuePasswordResetTokenAsync(string userId);
    Task<bool> HasActiveOtpAsync(string userId, string purpose);
    Task<bool> ValidateBooleanAsync(string userId, string purpose, string inputCode, bool deleteOnSuccess);
    Task ValidateAndConsumeOrThrowAsync(
        string userId,
        string purpose,
        string inputCode,
        string expiredMessage,
        string invalidMessage);
    Task ValidateAndConsumeResetCredentialOrThrowAsync(string userId, string otpOrToken);
    Task ClearPasswordResetTokensAsync(string userId);
}

