using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Exceptions;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;
using TheEmptyRoom.Infrastructure.Ultilities;

namespace TheEmptyRoom.Infrastructure.Services;

public class SessionService : ISessionService
{
    private readonly IUserRepository _userRepository;
    private readonly JwtTokenGenerator _jwtTokenGenerator;
    private readonly AuthOptions _authOptions;
    private readonly ILogger<SessionService> _logger;

    public SessionService(
        IUserRepository userRepository,
        JwtTokenGenerator jwtTokenGenerator,
        IOptions<AuthOptions> authOptions,
        ILogger<SessionService> logger)
    {
        _userRepository = userRepository;
        _jwtTokenGenerator = jwtTokenGenerator;
        _authOptions = authOptions.Value;
        _logger = logger;
    }

    public async Task EnsureNotBannedOrAutoUnbanAsync(User user)
    {
        if (!string.Equals(user.Status, "BANNED", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (user.BanInfo?.BannedUntil != null && user.BanInfo.BannedUntil.Value <= DateTime.UtcNow)
        {
            if (!string.IsNullOrWhiteSpace(user.Id))
            {
                await _userRepository.UnbanUserAsync(user.Id);
            }

            user.Status = "ACTIVE";
            user.BanInfo = null;
            _logger.LogInformation("Temporary ban expired for user {UserId}. Automatically unbanned.", user.Id);
            return;
        }

        var durationText = user.BanInfo?.DurationText ?? "Tạm thời";
        var reason = user.BanInfo?.Reason ?? "Vi phạm quy định hệ thống";
        throw new UserBannedException(user.BanInfo, $"Tài khoản của bạn đã bị khóa ({durationText}). Lý do: {reason}.");
    }

    public async Task<(User User, string Token)> StartSessionAsync(User user, string? platform = null)
    {
        var normalizedPlatform = LoginPlatform.Normalize(platform);
        var now = DateTime.UtcNow;
        var sessionId = Guid.NewGuid().ToString();

        var acquired = await _userRepository.TrySetOnlineAsync(
            user.Id!,
            normalizedPlatform,
            now,
            sessionId,
            _authOptions.OnlineTtl);

        if (!acquired)
        {
            throw new AccountAlreadyOnlineException(normalizedPlatform);
        }

        user.LastLogin = now;
        if (normalizedPlatform == LoginPlatform.Game)
        {
            user.IsGameOnline = true;
            user.GameLastSeenAt = now;
            user.ActiveGameSessionId = sessionId;
        }
        else
        {
            user.IsWebOnline = true;
            user.WebLastSeenAt = now;
            user.ActiveWebSessionId = sessionId;
        }

        await _userRepository.EnsureUserHasDefaultSkinAsync(user);

        var token = _jwtTokenGenerator.GenerateToken(user, normalizedPlatform, sessionId);
        return (user, token);
    }

    public async Task<(User User, string Token)> IssueWebSessionAsync(string userId)
    {
        var user = await _userRepository.GetByIdAsync(userId);
        if (user == null)
        {
            throw new UnauthorizedAccessException("User not found.");
        }

        await EnsureNotBannedOrAutoUnbanAsync(user);

        if (!user.IsEmailVerified)
        {
            throw new AccountNotVerifiedException(user.Email, user.Username, "Tài khoản chưa được kích hoạt.");
        }

        // Replace any existing web session because this is an explicit SSO handoff from the authenticated game client.
        var now = DateTime.UtcNow;
        var sessionId = Guid.NewGuid().ToString();
        await _userRepository.ForceSetOnlineAsync(user.Id!, LoginPlatform.Web, now, sessionId);

        user.LastLogin = now;
        user.IsWebOnline = true;
        user.WebLastSeenAt = now;
        user.ActiveWebSessionId = sessionId;

        await _userRepository.EnsureUserHasDefaultSkinAsync(user);

        var token = _jwtTokenGenerator.GenerateToken(user, LoginPlatform.Web, sessionId);
        return (user, token);
    }

    public async Task LogoutAsync(string userId, string platform, string? sessionId = null)
    {
        var normalizedPlatform = LoginPlatform.Normalize(platform);
        await _userRepository.SetOfflineAsync(userId, normalizedPlatform, sessionId);
    }

    public async Task<bool> HeartbeatAsync(string userId, string platform, string? sessionId = null)
    {
        var normalizedPlatform = LoginPlatform.Normalize(platform);
        return await _userRepository.UpdateHeartbeatAsync(userId, normalizedPlatform, sessionId, DateTime.UtcNow);
    }

    public async Task<bool> IsSessionActiveAsync(string userId, string platform, string sessionId)
    {
        var normalizedPlatform = LoginPlatform.Normalize(platform);
        return await _userRepository.IsSessionActiveAsync(userId, normalizedPlatform, sessionId);
    }
}

