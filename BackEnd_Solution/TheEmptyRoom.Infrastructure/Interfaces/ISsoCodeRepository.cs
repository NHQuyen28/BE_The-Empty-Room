using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface ISsoCodeRepository
{
    Task CreateAsync(SsoCode ssoCode);
    Task<SsoCode?> ConsumeAsync(string code, DateTime utcNow);
}

