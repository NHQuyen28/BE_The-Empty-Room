using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface IOtpTokenRepository
{
    Task<OtpToken?> GetAsync(string userId, string purpose);
    Task UpsertAsync(OtpToken token);
    Task IncrementAttemptsAsync(string userId, string purpose);
    Task DeleteAsync(string userId, string purpose);
    Task DeleteByUserIdAsync(string userId);
}
