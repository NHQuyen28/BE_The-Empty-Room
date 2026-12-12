using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public enum OtpConsumeStatus
{
    Success,
    NotFoundOrExpired,
    InvalidCode,
    LockedOut
}

public interface IOtpTokenRepository
{
    Task<OtpToken?> GetAsync(string userId, string purpose);
    Task UpsertAsync(OtpToken token);
    Task IncrementAttemptsAsync(string userId, string purpose);
    Task DeleteAsync(string userId, string purpose);
    Task DeleteByUserIdAsync(string userId);

    /// <summary>
    /// Atomically validates and consumes a matching, non-expired OTP token below the max attempt threshold.
    /// On mismatch, atomically increments Attempts and deletes the token if maxAttempts is reached.
    /// </summary>
    Task<OtpConsumeStatus> ValidateAndConsumeAtomicAsync(
        string userId,
        string purpose,
        string inputCode,
        DateTime utcNow,
        int maxAttempts,
        bool deleteOnSuccess = true);
}
