using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Repositories;

public class UserRepository : IUserRepository
{
    private readonly MongoDbContext _context;

    public UserRepository(MongoDbContext context)
    {
        _context = context;
    }

    public async Task<List<User>> GetAllAsync()
    {
        return await _context.Users.Find(_ => true).ToListAsync();
    }

    public async Task<List<User>> GetAllAsync(int page, int pageSize)
    {
        return await _context.Users
            .Find(_ => true)
            .Skip((page - 1) * pageSize)
            .Limit(pageSize)
            .ToListAsync();
    }

    public async Task<User?> GetByIdAsync(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;

        if (ObjectId.TryParse(id, out _))
        {
            return await _context.Users.Find(u => u.Id == id).FirstOrDefaultAsync();
        }

        // Support special FE mock ID "USR-8901" (Admin root alias)
        if (string.Equals(id, "USR-8901", StringComparison.OrdinalIgnoreCase))
        {
            var adminUser = await _context.Users
                .Find(u => u.Role == "admin")
                .FirstOrDefaultAsync();
            if (adminUser != null) return adminUser;
        }

        // Fallback: If not a valid ObjectId, search by username or email
        return await GetByUsernameAsync(id) ?? await GetByEmailAsync(id);
    }

    private static BsonRegularExpression ExactCaseInsensitiveRegex(string value)
    {
        return new BsonRegularExpression($"^{Regex.Escape(value.Trim())}$", "i");
    }

    public async Task<User?> GetByUsernameAsync(string username)
    {
        var filter = Builders<User>.Filter.Regex(u => u.Username, ExactCaseInsensitiveRegex(username));
        return await _context.Users.Find(filter).FirstOrDefaultAsync();
    }

    public async Task<User?> GetByEmailAsync(string email)
    {
        var filter = Builders<User>.Filter.Regex(u => u.Email, ExactCaseInsensitiveRegex(email));
        return await _context.Users.Find(filter).FirstOrDefaultAsync();
    }

    public async Task<User?> GetByUsernameOrEmailAsync(string identifier)
    {
        var regex = ExactCaseInsensitiveRegex(identifier);
        var filter = Builders<User>.Filter.Or(
            Builders<User>.Filter.Regex(u => u.Username, regex),
            Builders<User>.Filter.Regex(u => u.Email, regex));
        return await _context.Users.Find(filter).FirstOrDefaultAsync();
    }

    public async Task<bool> ExistsByUsernameAsync(string username)
    {
        var filter = Builders<User>.Filter.Regex(u => u.Username, ExactCaseInsensitiveRegex(username));
        return await _context.Users.Find(filter).AnyAsync();
    }

    public async Task<bool> ExistsByEmailAsync(string email)
    {
        var filter = Builders<User>.Filter.Regex(u => u.Email, ExactCaseInsensitiveRegex(email));
        return await _context.Users.Find(filter).AnyAsync();
    }

    public async Task<User> CreateAsync(User user)
    {
        await _context.Users.InsertOneAsync(user);
        return user;
    }

    public async Task UpdateAsync(User user)
    {
        await _context.Users.ReplaceOneAsync(u => u.Id == user.Id, user);
    }

    private static readonly TimeSpan GameOnlineTtl = TimeSpan.FromSeconds(90);

    public async Task<bool> TrySetOnlineAsync(string userId, string platform, DateTime lastLogin)
    {
        var normalized = LoginPlatform.Normalize(platform);
        var idFilter = Builders<User>.Filter.Eq(u => u.Id, userId);

        FilterDefinition<User> notOnlineFilter;
        UpdateDefinition<User> update;

        if (normalized == LoginPlatform.Game)
        {
            var staleThreshold = lastLogin.Subtract(GameOnlineTtl);
            notOnlineFilter = Builders<User>.Filter.Or(
                Builders<User>.Filter.Ne(u => u.IsGameOnline, true),
                Builders<User>.Filter.Eq(u => u.GameLastSeenAt, null),
                Builders<User>.Filter.Lt(u => u.GameLastSeenAt, staleThreshold)
            );
            update = Builders<User>.Update
                .Set(u => u.IsGameOnline, true)
                .Set(u => u.GameLastSeenAt, lastLogin)
                .Set(u => u.LastLogin, lastLogin);
        }
        else
        {
            notOnlineFilter = Builders<User>.Filter.Ne(u => u.IsWebOnline, true);
            update = Builders<User>.Update
                .Set(u => u.IsWebOnline, true)
                .Set(u => u.LastLogin, lastLogin);
        }

        var result = await _context.Users.UpdateOneAsync(
            Builders<User>.Filter.And(idFilter, notOnlineFilter),
            update);

        return result.ModifiedCount > 0;
    }

    public async Task SetOfflineAsync(string userId, string platform)
    {
        var normalized = LoginPlatform.Normalize(platform);
        var filter = Builders<User>.Filter.Eq(u => u.Id, userId);

        UpdateDefinition<User> update = normalized == LoginPlatform.Game
            ? Builders<User>.Update.Set(u => u.IsGameOnline, false).Set(u => u.GameLastSeenAt, null)
            : Builders<User>.Update.Set(u => u.IsWebOnline, false);

        await _context.Users.UpdateOneAsync(filter, update);
    }

    public async Task UpdateGameHeartbeatAsync(string userId, DateTime timestamp)
    {
        var filter = Builders<User>.Filter.Eq(u => u.Id, userId);
        var update = Builders<User>.Update
            .Set(u => u.IsGameOnline, true)
            .Set(u => u.GameLastSeenAt, timestamp);

        await _context.Users.UpdateOneAsync(filter, update);
    }

    public async Task DeleteAsync(string id)
    {
        await _context.Users.DeleteOneAsync(u => u.Id == id);
    }

    public async Task<bool> AddOwnedItemKeyAsync(string userId, string itemKey, decimal spentAmount = 0)
    {
        var filter = Builders<User>.Filter.Eq(u => u.Id, userId);
        var update = Builders<User>.Update
            .AddToSet(u => u.OwnedItemKeys, itemKey)
            .Inc(u => u.TotalSpent, spentAmount)
            .Inc(u => u.OrderCount, 1);

        var result = await _context.Users.UpdateOneAsync(filter, update);
        return result.ModifiedCount > 0;
    }

    public async Task<bool> HasItemAsync(string userId, string itemKey)
    {
        var filter = Builders<User>.Filter.And(
            Builders<User>.Filter.Eq(u => u.Id, userId),
            Builders<User>.Filter.AnyEq(u => u.OwnedItemKeys, itemKey)
        );

        return await _context.Users.Find(filter).AnyAsync();
    }

    public async Task<(List<User> Items, long TotalCount)> GetUsersAsync(int page, int limit, string? search = null, string? status = null)
    {
        var filterBuilder = Builders<User>.Filter;
        var filters = new List<FilterDefinition<User>>();

        if (!string.IsNullOrWhiteSpace(status) && !string.Equals(status, "all", StringComparison.OrdinalIgnoreCase))
        {
            filters.Add(filterBuilder.Eq(u => u.Status, status.Trim().ToUpperInvariant()));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var cleanSearch = search.Trim();
            var regex = new BsonRegularExpression(Regex.Escape(cleanSearch), "i");
            var searchFilter = filterBuilder.Or(
                filterBuilder.Regex(u => u.Username, regex),
                filterBuilder.Regex(u => u.Email, regex),
                filterBuilder.Regex(u => u.DisplayName, regex)
            );
            filters.Add(searchFilter);
        }

        var filter = filters.Count > 0 ? filterBuilder.And(filters) : filterBuilder.Empty;

        var totalCount = await _context.Users.CountDocumentsAsync(filter);
        var skip = Math.Max(0, (page - 1) * limit);

        var items = await _context.Users
            .Find(filter)
            .SortByDescending(u => u.CreatedAt)
            .Skip(skip)
            .Limit(limit)
            .ToListAsync();

        return (items, totalCount);
    }

    public async Task<long> GetTotalUsersCountAsync()
    {
        return await _context.Users.CountDocumentsAsync(_ => true);
    }

    public async Task<long> GetPayingUsersCountAsync()
    {
        var filter = Builders<User>.Filter.Gt(u => u.TotalSpent, 0);
        return await _context.Users.CountDocumentsAsync(filter);
    }

    public async Task<List<User>> GetRecentUsersAsync(int limit)
    {
        return await _context.Users
            .Find(_ => true)
            .SortByDescending(u => u.CreatedAt)
            .Limit(limit)
            .ToListAsync();
    }
}
