using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Services;

public class SsoService : ISsoService
{
    private readonly ISsoCodeRepository _ssoCodeRepository;
    private readonly ISessionService _sessionService;
    private readonly AuthOptions _authOptions;

    public SsoService(
        ISsoCodeRepository ssoCodeRepository,
        ISessionService sessionService,
        IOptions<AuthOptions> authOptions)
    {
        _ssoCodeRepository = ssoCodeRepository;
        _sessionService = sessionService;
        _authOptions = authOptions.Value;
    }

    public async Task<(string Code, int ExpiresInSeconds)> IssueSsoCodeAsync(string userId)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            throw new UnauthorizedAccessException("User identity is missing.");
        }

        var code = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');

        var now = DateTime.UtcNow;
        var ttl = _authOptions.SsoCodeTtl;

        await _ssoCodeRepository.CreateAsync(new SsoCode
        {
            Code = code,
            UserId = userId,
            CreatedAt = now,
            ExpiresAt = now.Add(ttl)
        });

        return (code, (int)ttl.TotalSeconds);
    }

    public async Task<(User User, string Token)> ExchangeSsoCodeAsync(string code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            throw new UnauthorizedAccessException("Invalid or expired SSO code.");
        }

        var ssoCode = await _ssoCodeRepository.ConsumeAsync(code.Trim(), DateTime.UtcNow);
        if (ssoCode == null || string.IsNullOrWhiteSpace(ssoCode.UserId))
        {
            throw new UnauthorizedAccessException("Invalid or expired SSO code.");
        }

        return await _sessionService.IssueWebSessionAsync(ssoCode.UserId);
    }
}

