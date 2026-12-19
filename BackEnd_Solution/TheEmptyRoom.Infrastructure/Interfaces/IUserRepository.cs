using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface IUserRepository
{
    Task<List<User>> GetAllAsync();
    Task<List<User>> GetAllAsync(int page, int pageSize);
    Task<User?> GetByIdAsync(string id, IClientSessionHandle? session = null);
    Task<User?> GetByUsernameAsync(string username);
    Task<User?> GetByEmailAsync(string email);
    Task<User?> GetByUsernameOrEmailAsync(string identifier);
    Task<bool> ExistsByUsernameAsync(string username);
    Task<bool> ExistsByEmailAsync(string email);
    Task<User> CreateAsync(User user);
    Task<bool> TrySetOnlineAsync(string userId, string platform, DateTime lastLogin, string? sessionId = null, TimeSpan? onlineTtl = null, string? deviceId = null);
    Task ForceSetOnlineAsync(string userId, string platform, DateTime lastLogin, string? sessionId = null, string? deviceId = null);
    Task SetOfflineAsync(string userId, string platform, string? sessionId = null);
    Task<bool> UpdateHeartbeatAsync(string userId, string platform, string? sessionId, DateTime timestamp);
    Task<bool> IsSessionActiveAsync(string userId, string platform, string sessionId);
    Task<User?> ActivateUserAsync(string userId, string? platform = null, string? sessionId = null, DateTime? activatedAt = null, string defaultItemKey = DefaultSkins.DefaultCharacterId);
    Task<bool> UpdatePasswordAndRevokeSessionsAsync(string userId, string hashedPassword);
    Task<User?> UpdateProfileFieldsAsync(string userId, string? displayName, string? bio);
    Task<User?> BanUserAndRevokeSessionsAsync(string userId, UserBanInfo banInfo);
    Task<User?> UnbanUserAsync(string userId);
    Task<User?> AdminUpdateUserFieldsAsync(string userId, string? role, string? status, string? displayName, string? bio, bool revokeSessions = false);
    Task DeleteAsync(string id);
    Task<bool> AddOwnedItemKeyAsync(string userId, string itemKey, decimal spentAmount = 0, IClientSessionHandle? session = null);
    Task<bool> GrantFreeItemKeyAsync(string userId, string itemKey, IClientSessionHandle? session = null);
    Task<bool> HasItemAsync(string userId, string itemKey);
    Task<long> EnsureDefaultSkinForAllUsersAsync(string defaultItemKey = DefaultSkins.DefaultCharacterId);
    Task<bool> EnsureUserHasDefaultSkinAsync(User user, string defaultItemKey = DefaultSkins.DefaultCharacterId);
    Task<(List<User> Items, long TotalCount)> GetUsersAsync(int page, int limit, string? search = null, string? status = null);
    Task<long> GetTotalUsersCountAsync();
    Task<long> GetActiveNonAdminUsersCountAsync();
    Task<long> GetPayingUsersCountAsync();
    Task<Dictionary<string, long>> GetDailyNewUsersAsync(DateTime startUtc, string timeZoneOffset = "+07:00");
    Task<List<User>> GetRecentUsersAsync(int limit);
    Task<List<User>> GetByIdsAsync(IReadOnlyCollection<string> ids);
    Task<List<User>> SearchActiveByUsernameAsync(string keyword, string excludeUserId, int limit);
}
