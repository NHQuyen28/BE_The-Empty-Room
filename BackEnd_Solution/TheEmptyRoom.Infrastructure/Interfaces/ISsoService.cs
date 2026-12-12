using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface ISsoService
{
    Task<(string Code, int ExpiresInSeconds)> IssueSsoCodeAsync(string userId);
    Task<(User User, string Token)> ExchangeSsoCodeAsync(string code);
}

