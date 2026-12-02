using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface IUserRepository
{
    Task<List<User>> GetAllAsync();
    Task<List<User>> GetAllAsync(int page, int pageSize);
    Task<User?> GetByIdAsync(string id);
    Task<User?> GetByUsernameAsync(string username);
    Task<User?> GetByEmailAsync(string email);
    Task<User?> GetByUsernameOrEmailAsync(string identifier);
    Task<bool> ExistsByUsernameAsync(string username);
    Task<bool> ExistsByEmailAsync(string email);
    Task<User> CreateAsync(User user);
    Task UpdateAsync(User user);
    Task<bool> TrySetOnlineAsync(string userId, string platform, DateTime lastLogin);
    Task SetOfflineAsync(string userId, string platform);
    Task UpdateGameHeartbeatAsync(string userId, DateTime timestamp);
    Task DeleteAsync(string id);
    Task<bool> AddOwnedItemKeyAsync(string userId, string itemKey, decimal spentAmount = 0);
    Task<bool> HasItemAsync(string userId, string itemKey);
    Task<long> EnsureDefaultSkinForAllUsersAsync(string defaultItemKey = DefaultSkins.DefaultCharacterId);
    Task<bool> EnsureUserHasDefaultSkinAsync(User user, string defaultItemKey = DefaultSkins.DefaultCharacterId);
    Task<(List<User> Items, long TotalCount)> GetUsersAsync(int page, int limit, string? search = null, string? status = null);
    Task<long> GetTotalUsersCountAsync();
    Task<long> GetPayingUsersCountAsync();
    Task<List<User>> GetRecentUsersAsync(int limit);
}
