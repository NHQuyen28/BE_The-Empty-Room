using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface ISessionService
{
    Task EnsureNotBannedOrAutoUnbanAsync(User user);
    Task<(User User, string Token)> StartSessionAsync(User user, string? platform = null, string? deviceId = null);
    Task<(User User, string Token)> ForceStartSessionAsync(User user, string? platform = null, string? deviceId = null);
    Task<(User User, string Token)> IssueWebSessionAsync(string userId);
    Task LogoutAsync(string userId, string platform, string? sessionId = null);
    Task<bool> HeartbeatAsync(string userId, string platform, string? sessionId = null);
    Task<bool> IsSessionActiveAsync(string userId, string platform, string sessionId);
}

