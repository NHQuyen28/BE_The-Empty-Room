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

    private static readonly FindOptions CaseInsensitiveFindOptions = new()
    {
        Collation = MongoDbContext.CaseInsensitiveCollation
    };

    private static readonly SortDefinition<User> DefaultCreatedAtSort = Builders<User>.Sort
        .Descending(u => u.CreatedAt)
        .Descending(u => u.Id);

    public async Task<List<User>> GetAllAsync()
    {
        return await _context.Users.Find(_ => true).Sort(DefaultCreatedAtSort).ToListAsync();
    }

    public async Task<List<User>> GetAllAsync(int page, int pageSize)
    {
        return await _context.Users
            .Find(_ => true)
            .Sort(DefaultCreatedAtSort)
            .Skip((page - 1) * pageSize)
            .Limit(pageSize)
            .ToListAsync();
    }

    public async Task<User?> GetByIdAsync(string id, IClientSessionHandle? session = null)
    {
        if (string.IsNullOrWhiteSpace(id) || !ObjectId.TryParse(id, out _))
        {
            return null;
        }

        var query = session is not null
            ? _context.Users.Find(session, u => u.Id == id)
            : _context.Users.Find(u => u.Id == id);
        return await query.FirstOrDefaultAsync();
    }

    private static BsonRegularExpression ExactCaseInsensitiveRegex(string value)
    {
        return new BsonRegularExpression($"^{Regex.Escape(value.Trim())}$", "i");
    }

    public async Task<User?> GetByUsernameAsync(string username)
    {
        if (string.IsNullOrWhiteSpace(username)) return null;
        var filter = Builders<User>.Filter.Eq(u => u.Username, username.Trim());
        return await _context.Users.Find(filter, CaseInsensitiveFindOptions).FirstOrDefaultAsync();
    }

    public async Task<User?> GetByEmailAsync(string email)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        var normalizedEmail = email.Trim().ToLowerInvariant();
        var filter = Builders<User>.Filter.Eq(u => u.Email, normalizedEmail);
        return await _context.Users.Find(filter, CaseInsensitiveFindOptions).FirstOrDefaultAsync();
    }

    public async Task<User?> GetByUsernameOrEmailAsync(string identifier)
    {
        if (string.IsNullOrWhiteSpace(identifier)) return null;
        var trimmed = identifier.Trim();
        var normalizedEmail = trimmed.ToLowerInvariant();
        var filter = Builders<User>.Filter.Or(
            Builders<User>.Filter.Eq(u => u.Username, trimmed),
            Builders<User>.Filter.Eq(u => u.Email, normalizedEmail));
        return await _context.Users.Find(filter, CaseInsensitiveFindOptions).FirstOrDefaultAsync();
    }

    public async Task<bool> ExistsByUsernameAsync(string username)
    {
        if (string.IsNullOrWhiteSpace(username)) return false;
        var filter = Builders<User>.Filter.Eq(u => u.Username, username.Trim());
        return await _context.Users.Find(filter, CaseInsensitiveFindOptions).AnyAsync();
    }

    public async Task<bool> ExistsByEmailAsync(string email)
    {
        if (string.IsNullOrWhiteSpace(email)) return false;
        var normalizedEmail = email.Trim().ToLowerInvariant();
        var filter = Builders<User>.Filter.Eq(u => u.Email, normalizedEmail);
        return await _context.Users.Find(filter, CaseInsensitiveFindOptions).AnyAsync();
    }

    public async Task<User> CreateAsync(User user)
    {
        user.Username = user.Username.Trim();
        user.Email = user.Email.Trim().ToLowerInvariant();
        await _context.Users.InsertOneAsync(user);
        return user;
    }

    private static readonly TimeSpan DefaultOnlineTtl = TimeSpan.FromSeconds(90);

    public async Task<bool> TrySetOnlineAsync(string userId, string platform, DateTime lastLogin, string? sessionId = null, TimeSpan? onlineTtl = null, string? deviceId = null)
    {
        var normalized = LoginPlatform.Normalize(platform);
        var effectiveTtl = onlineTtl ?? DefaultOnlineTtl;
        var idFilter = Builders<User>.Filter.Eq(u => u.Id, userId);

        FilterDefinition<User> notOnlineFilter;
        UpdateDefinition<User> update;

        if (normalized == LoginPlatform.Game)
        {
            var staleThreshold = lastLogin.Subtract(effectiveTtl);
            var conditions = new List<FilterDefinition<User>>
            {
                Builders<User>.Filter.Ne(u => u.IsGameOnline, true),
                Builders<User>.Filter.Eq(u => u.GameLastSeenAt, null),
                Builders<User>.Filter.Lt(u => u.GameLastSeenAt, staleThreshold)
            };

            // AAA crash reconnect: same physical device reconnecting after game crash/Alt+F4 reclaims immediately without 90s lock.
            if (!string.IsNullOrWhiteSpace(deviceId))
            {
                conditions.Add(Builders<User>.Filter.Eq(u => u.ActiveGameDeviceId, deviceId));
            }

            notOnlineFilter = Builders<User>.Filter.Or(conditions);
            update = Builders<User>.Update
                .Set(u => u.IsGameOnline, true)
                .Set(u => u.GameLastSeenAt, lastLogin)
                .Set(u => u.ActiveGameSessionId, sessionId)
                .Set(u => u.ActiveGameDeviceId, deviceId)
                .Set(u => u.LastLogin, lastLogin);
        }
        else
        {
            // Strict Web <-> Web isolation: block second Web login while an active Web session is alive.
            var staleThreshold = lastLogin.Subtract(effectiveTtl);
            notOnlineFilter = Builders<User>.Filter.Or(
                Builders<User>.Filter.Ne(u => u.IsWebOnline, true),
                Builders<User>.Filter.Eq(u => u.WebLastSeenAt, null),
                Builders<User>.Filter.Lt(u => u.WebLastSeenAt, staleThreshold)
            );
            update = Builders<User>.Update
                .Set(u => u.IsWebOnline, true)
                .Set(u => u.WebLastSeenAt, lastLogin)
                .Set(u => u.ActiveWebSessionId, sessionId)
                .Set(u => u.ActiveWebDeviceId, deviceId)
                .Set(u => u.LastLogin, lastLogin);
        }

        var result = await _context.Users.UpdateOneAsync(
            Builders<User>.Filter.And(idFilter, notOnlineFilter),
            update);

        return result.ModifiedCount > 0;
    }

    public async Task ForceSetOnlineAsync(string userId, string platform, DateTime lastLogin, string? sessionId = null, string? deviceId = null)
    {
        var normalized = LoginPlatform.Normalize(platform);
        var filter = Builders<User>.Filter.Eq(u => u.Id, userId);

        UpdateDefinition<User> update = normalized == LoginPlatform.Game
            ? Builders<User>.Update
                .Set(u => u.IsGameOnline, true)
                .Set(u => u.GameLastSeenAt, lastLogin)
                .Set(u => u.ActiveGameSessionId, sessionId)
                .Set(u => u.ActiveGameDeviceId, deviceId)
                .Set(u => u.LastLogin, lastLogin)
            : Builders<User>.Update
                .Set(u => u.IsWebOnline, true)
                .Set(u => u.WebLastSeenAt, lastLogin)
                .Set(u => u.ActiveWebSessionId, sessionId)
                .Set(u => u.ActiveWebDeviceId, deviceId)
                .Set(u => u.LastLogin, lastLogin);

        await _context.Users.UpdateOneAsync(filter, update);
    }

    public async Task SetOfflineAsync(string userId, string platform, string? sessionId = null)
    {
        var normalized = LoginPlatform.Normalize(platform);
        var filters = new List<FilterDefinition<User>>
        {
            Builders<User>.Filter.Eq(u => u.Id, userId)
        };

        if (!string.IsNullOrWhiteSpace(sessionId))
        {
            // Strictly match the active session ID for the target platform (no null fallback).
            filters.Add(normalized == LoginPlatform.Game
                ? Builders<User>.Filter.Eq(u => u.ActiveGameSessionId, sessionId)
                : Builders<User>.Filter.Eq(u => u.ActiveWebSessionId, sessionId));
        }

        UpdateDefinition<User> update = normalized == LoginPlatform.Game
            ? Builders<User>.Update
                .Set(u => u.IsGameOnline, false)
                .Unset(u => u.GameLastSeenAt)
                .Unset(u => u.ActiveGameSessionId)
                .Unset(u => u.ActiveGameDeviceId)
            : Builders<User>.Update
                .Set(u => u.IsWebOnline, false)
                .Unset(u => u.WebLastSeenAt)
                .Unset(u => u.ActiveWebSessionId)
                .Unset(u => u.ActiveWebDeviceId);

        await _context.Users.UpdateOneAsync(Builders<User>.Filter.And(filters), update);
    }

    public async Task<bool> UpdateHeartbeatAsync(string userId, string platform, string? sessionId, DateTime timestamp)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return false;
        }

        var normalized = LoginPlatform.Normalize(platform);
        var isGame = normalized == LoginPlatform.Game;

        var filter = Builders<User>.Filter.And(
            Builders<User>.Filter.Eq(u => u.Id, userId),
            Builders<User>.Filter.Eq(u => u.Status, "ACTIVE"),
            isGame
                ? Builders<User>.Filter.Eq(u => u.IsGameOnline, true)
                : Builders<User>.Filter.Eq(u => u.IsWebOnline, true),
            isGame
                ? Builders<User>.Filter.Eq(u => u.ActiveGameSessionId, sessionId)
                : Builders<User>.Filter.Eq(u => u.ActiveWebSessionId, sessionId)
        );

        UpdateDefinition<User> update = isGame
            ? Builders<User>.Update.Set(u => u.GameLastSeenAt, timestamp)
            : Builders<User>.Update.Set(u => u.WebLastSeenAt, timestamp);

        var result = await _context.Users.UpdateOneAsync(filter, update);
        return result.MatchedCount > 0;
    }

    public async Task<bool> IsSessionActiveAsync(string userId, string platform, string sessionId)
    {
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(sessionId))
        {
            return false;
        }

        var normalized = LoginPlatform.Normalize(platform);
        var isGame = normalized == LoginPlatform.Game;

        var filter = Builders<User>.Filter.And(
            Builders<User>.Filter.Eq(u => u.Id, userId),
            Builders<User>.Filter.Eq(u => u.Status, "ACTIVE"),
            isGame
                ? Builders<User>.Filter.Eq(u => u.IsGameOnline, true)
                : Builders<User>.Filter.Eq(u => u.IsWebOnline, true),
            isGame
                ? Builders<User>.Filter.Eq(u => u.ActiveGameSessionId, sessionId)
                : Builders<User>.Filter.Eq(u => u.ActiveWebSessionId, sessionId)
        );

        return await _context.Users.Find(filter).AnyAsync();
    }

    public async Task<User?> ActivateUserAsync(
        string userId,
        string? platform = null,
        string? sessionId = null,
        DateTime? activatedAt = null,
        string defaultItemKey = DefaultSkins.DefaultCharacterId)
    {
        var normalizedKey = defaultItemKey.Trim().ToLowerInvariant();
        var updates = new List<UpdateDefinition<User>>
        {
            Builders<User>.Update.Set(u => u.IsEmailVerified, true),
            Builders<User>.Update.Set(u => u.Status, "ACTIVE"),
            Builders<User>.Update.AddToSet(u => u.OwnedItemKeys, normalizedKey)
        };

        if (!string.IsNullOrWhiteSpace(platform) && !string.IsNullOrWhiteSpace(sessionId))
        {
            var normalizedPlatform = LoginPlatform.Normalize(platform);
            var now = activatedAt ?? DateTime.UtcNow;
            updates.Add(Builders<User>.Update.Set(u => u.LastLogin, now));

            if (normalizedPlatform == LoginPlatform.Game)
            {
                updates.Add(Builders<User>.Update.Set(u => u.IsGameOnline, true));
                updates.Add(Builders<User>.Update.Set(u => u.GameLastSeenAt, now));
                updates.Add(Builders<User>.Update.Set(u => u.ActiveGameSessionId, sessionId));
            }
            else
            {
                updates.Add(Builders<User>.Update.Set(u => u.IsWebOnline, true));
                updates.Add(Builders<User>.Update.Set(u => u.WebLastSeenAt, now));
                updates.Add(Builders<User>.Update.Set(u => u.ActiveWebSessionId, sessionId));
            }
        }

        return await _context.Users.FindOneAndUpdateAsync(
            Builders<User>.Filter.Eq(u => u.Id, userId),
            Builders<User>.Update.Combine(updates),
            new FindOneAndUpdateOptions<User> { ReturnDocument = ReturnDocument.After });
    }

    public async Task<bool> UpdatePasswordAndRevokeSessionsAsync(string userId, string hashedPassword)
    {
        var update = Builders<User>.Update
            .Set(u => u.Password, hashedPassword)
            .Set(u => u.IsWebOnline, false)
            .Set(u => u.IsGameOnline, false)
            .Unset(u => u.WebLastSeenAt)
            .Unset(u => u.GameLastSeenAt)
            .Unset(u => u.ActiveWebSessionId)
            .Unset(u => u.ActiveGameSessionId)
            .Unset(u => u.ActiveWebDeviceId)
            .Unset(u => u.ActiveGameDeviceId);

        var result = await _context.Users.UpdateOneAsync(
            Builders<User>.Filter.Eq(u => u.Id, userId),
            update);

        return result.MatchedCount > 0;
    }

    public async Task<User?> UpdateProfileFieldsAsync(string userId, string? displayName, string? bio)
    {
        var updates = new List<UpdateDefinition<User>>();
        if (displayName != null)
        {
            updates.Add(Builders<User>.Update.Set(u => u.DisplayName, displayName.Trim()));
        }

        if (bio != null)
        {
            updates.Add(Builders<User>.Update.Set(u => u.Bio, bio.Trim()));
        }

        if (updates.Count == 0)
        {
            return await GetByIdAsync(userId);
        }

        return await _context.Users.FindOneAndUpdateAsync(
            Builders<User>.Filter.Eq(u => u.Id, userId),
            Builders<User>.Update.Combine(updates),
            new FindOneAndUpdateOptions<User> { ReturnDocument = ReturnDocument.After });
    }

    public async Task<User?> BanUserAndRevokeSessionsAsync(string userId, UserBanInfo banInfo)
    {
        var update = Builders<User>.Update
            .Set(u => u.Status, "BANNED")
            .Set(u => u.BanInfo, banInfo)
            .Set(u => u.IsWebOnline, false)
            .Set(u => u.IsGameOnline, false)
            .Unset(u => u.WebLastSeenAt)
            .Unset(u => u.GameLastSeenAt)
            .Unset(u => u.ActiveWebSessionId)
            .Unset(u => u.ActiveGameSessionId)
            .Unset(u => u.ActiveWebDeviceId)
            .Unset(u => u.ActiveGameDeviceId);

        return await _context.Users.FindOneAndUpdateAsync(
            Builders<User>.Filter.Eq(u => u.Id, userId),
            update,
            new FindOneAndUpdateOptions<User> { ReturnDocument = ReturnDocument.After });
    }

    public async Task<User?> UnbanUserAsync(string userId)
    {
        var update = Builders<User>.Update
            .Set(u => u.Status, "ACTIVE")
            .Unset(u => u.BanInfo);

        return await _context.Users.FindOneAndUpdateAsync(
            Builders<User>.Filter.Eq(u => u.Id, userId),
            update,
            new FindOneAndUpdateOptions<User> { ReturnDocument = ReturnDocument.After });
    }

    public async Task<User?> AdminUpdateUserFieldsAsync(string userId, string? role, string? status, string? displayName, string? bio, bool revokeSessions = false)
    {
        var updates = new List<UpdateDefinition<User>>();
        var shouldRevoke = revokeSessions;

        if (!string.IsNullOrWhiteSpace(role))
        {
            var normalizedRole = role.Trim().ToLowerInvariant();
            if (normalizedRole == "admin" || normalizedRole == "user")
            {
                updates.Add(Builders<User>.Update.Set(u => u.Role, normalizedRole));
            }
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            var normalizedStatus = status.Trim().ToUpperInvariant();
            if (normalizedStatus == "ACTIVE" || normalizedStatus == "PENDING" || normalizedStatus == "BANNED")
            {
                updates.Add(Builders<User>.Update.Set(u => u.Status, normalizedStatus));
                if (normalizedStatus == "BANNED")
                {
                    shouldRevoke = true;
                }
                else
                {
                    updates.Add(Builders<User>.Update.Unset(u => u.BanInfo));
                }
            }
        }

        if (shouldRevoke)
        {
            updates.Add(Builders<User>.Update.Set(u => u.IsWebOnline, false));
            updates.Add(Builders<User>.Update.Set(u => u.IsGameOnline, false));
            updates.Add(Builders<User>.Update.Unset(u => u.WebLastSeenAt));
            updates.Add(Builders<User>.Update.Unset(u => u.GameLastSeenAt));
            updates.Add(Builders<User>.Update.Unset(u => u.ActiveWebSessionId));
            updates.Add(Builders<User>.Update.Unset(u => u.ActiveGameSessionId));
            updates.Add(Builders<User>.Update.Unset(u => u.ActiveWebDeviceId));
            updates.Add(Builders<User>.Update.Unset(u => u.ActiveGameDeviceId));
        }

        if (bio != null)
        {
            updates.Add(Builders<User>.Update.Set(u => u.Bio, bio));
        }

        if (!string.IsNullOrWhiteSpace(displayName))
        {
            updates.Add(Builders<User>.Update.Set(u => u.DisplayName, displayName.Trim()));
        }

        if (updates.Count == 0)
        {
            return await GetByIdAsync(userId);
        }

        return await _context.Users.FindOneAndUpdateAsync(
            Builders<User>.Filter.Eq(u => u.Id, userId),
            Builders<User>.Update.Combine(updates),
            new FindOneAndUpdateOptions<User> { ReturnDocument = ReturnDocument.After });
    }

    public async Task DeleteAsync(string id)
    {
        await _context.Users.DeleteOneAsync(u => u.Id == id);
    }

    public async Task<bool> AddOwnedItemKeyAsync(string userId, string itemKey, decimal spentAmount = 0, IClientSessionHandle? session = null)
    {
        var normalizedKey = itemKey.Trim().ToLowerInvariant();
        // Atomic guard: only grant item and increment TotalSpent/OrderCount when user does NOT already own itemKey.
        var filter = Builders<User>.Filter.And(
            Builders<User>.Filter.Eq(u => u.Id, userId),
            Builders<User>.Filter.Not(Builders<User>.Filter.Regex("ownedItemKeys", ExactCaseInsensitiveRegex(normalizedKey)))
        );
        var update = Builders<User>.Update
            .AddToSet(u => u.OwnedItemKeys, normalizedKey)
            .Inc(u => u.TotalSpent, spentAmount)
            .Inc(u => u.OrderCount, 1);

        var result = session is not null
            ? await _context.Users.UpdateOneAsync(session, filter, update)
            : await _context.Users.UpdateOneAsync(filter, update);

        return result.MatchedCount > 0;
    }

    /// <summary>
    /// Atomically grants a free reward item to User.OwnedItemKeys without modifying TotalSpent or OrderCount.
    /// Returns false if user does not exist or already owns the item (case-insensitive).
    /// </summary>
    public async Task<bool> GrantFreeItemKeyAsync(string userId, string itemKey, IClientSessionHandle? session = null)
    {
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(itemKey))
            return false;

        var normalizedKey = itemKey.Trim().ToLowerInvariant();
        var filter = Builders<User>.Filter.And(
            Builders<User>.Filter.Eq(u => u.Id, userId),
            Builders<User>.Filter.Not(Builders<User>.Filter.Regex("ownedItemKeys", ExactCaseInsensitiveRegex(normalizedKey)))
        );
        var update = Builders<User>.Update.AddToSet(u => u.OwnedItemKeys, normalizedKey);

        var result = session is not null
            ? await _context.Users.UpdateOneAsync(session, filter, update)
            : await _context.Users.UpdateOneAsync(filter, update);

        return result.ModifiedCount > 0;
    }

    public async Task<bool> HasItemAsync(string userId, string itemKey)
    {
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(itemKey))
            return false;

        var regex = ExactCaseInsensitiveRegex(itemKey);
        var filter = Builders<User>.Filter.And(
            Builders<User>.Filter.Eq(u => u.Id, userId),
            Builders<User>.Filter.Regex("ownedItemKeys", regex)
        );

        return await _context.Users.Find(filter).AnyAsync();
    }

    public async Task<long> EnsureDefaultSkinForAllUsersAsync(string defaultItemKey = DefaultSkins.DefaultCharacterId)
    {
        var normalizedKey = defaultItemKey.Trim().ToLowerInvariant();
        var regex = ExactCaseInsensitiveRegex(normalizedKey);

        // Khởi tạo ownedItemKeys = [defaultItemKey] nếu field bị null hoặc chưa tồn tại
        var nullOrMissingFilter = Builders<User>.Filter.Or(
            Builders<User>.Filter.Exists("ownedItemKeys", false),
            Builders<User>.Filter.Eq("ownedItemKeys", BsonNull.Value)
        );
        var initResult = await _context.Users.UpdateManyAsync(
            nullOrMissingFilter,
            Builders<User>.Update.Set(u => u.OwnedItemKeys, new List<string> { normalizedKey })
        );

        // Thêm defaultItemKey vào các document đã có mảng nhưng chưa chứa defaultItemKey (case-insensitive)
        var missingKeyFilter = Builders<User>.Filter.Not(
            Builders<User>.Filter.Regex("ownedItemKeys", regex)
        );
        var addResult = await _context.Users.UpdateManyAsync(
            missingKeyFilter,
            Builders<User>.Update.AddToSet(u => u.OwnedItemKeys, normalizedKey)
        );

        return initResult.ModifiedCount + addResult.ModifiedCount;
    }

    public async Task<bool> EnsureUserHasDefaultSkinAsync(User user, string defaultItemKey = DefaultSkins.DefaultCharacterId)
    {
        if (user == null) return false;

        var normalizedKey = defaultItemKey.Trim().ToLowerInvariant();
        user.OwnedItemKeys ??= new List<string>();

        if (user.OwnedItemKeys.Any(k => string.Equals(k, normalizedKey, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        user.OwnedItemKeys.Add(normalizedKey);

        if (!string.IsNullOrWhiteSpace(user.Id))
        {
            var filter = Builders<User>.Filter.Eq(u => u.Id, user.Id);
            await _context.Users.UpdateOneAsync(
                filter,
                Builders<User>.Update.AddToSet(u => u.OwnedItemKeys, normalizedKey)
            );
        }

        return true;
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
            .Sort(DefaultCreatedAtSort)
            .Skip(skip)
            .Limit(limit)
            .ToListAsync();

        return (items, totalCount);
    }

    public async Task<long> GetTotalUsersCountAsync()
    {
        return await _context.Users.CountDocumentsAsync(_ => true);
    }

    public async Task<long> GetActiveNonAdminUsersCountAsync()
    {
        var filter = Builders<User>.Filter.And(
            Builders<User>.Filter.Ne(u => u.Status, "PENDING"),
            Builders<User>.Filter.Nin(u => u.Role, new[] { "admin", "ADMIN" })
        );
        return await _context.Users.CountDocumentsAsync(filter);
    }

    public async Task<long> GetPayingUsersCountAsync()
    {
        var filter = Builders<User>.Filter.Gt(u => u.TotalSpent, 0);
        return await _context.Users.CountDocumentsAsync(filter);
    }

    public async Task<Dictionary<string, long>> GetDailyNewUsersAsync(DateTime startUtc, string timeZoneOffset = "+07:00")
    {
        var pipeline = new[]
        {
            new BsonDocument("$match", new BsonDocument("createdAt", new BsonDocument("$gte", startUtc))),
            new BsonDocument("$group", new BsonDocument
            {
                {
                    "_id",
                    new BsonDocument("$dateToString", new BsonDocument
                    {
                        { "format", "%Y-%m-%d" },
                        { "date", "$createdAt" },
                        { "timezone", timeZoneOffset }
                    })
                },
                { "count", new BsonDocument("$sum", 1) }
            })
        };

        var docs = await _context.Users.Aggregate<BsonDocument>(pipeline).ToListAsync();
        var result = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var doc in docs)
        {
            if (doc.TryGetValue("_id", out var key) && key.IsString && doc.TryGetValue("count", out var count))
            {
                result[key.AsString] = count.ToInt64();
            }
        }
        return result;
    }

    public async Task<List<User>> GetRecentUsersAsync(int limit)
    {
        return await _context.Users
            .Find(_ => true)
            .Sort(DefaultCreatedAtSort)
            .Limit(limit)
            .ToListAsync();
    }

    public async Task<List<User>> GetByIdsAsync(IReadOnlyCollection<string> ids)
    {
        var validIds = ids.Where(id => ObjectId.TryParse(id, out _)).Distinct(StringComparer.Ordinal).ToList();
        if (validIds.Count == 0)
            return new List<User>();

        return await _context.Users
            .Find(Builders<User>.Filter.In(u => u.Id, validIds))
            .ToListAsync();
    }

    public async Task<List<User>> SearchActiveByUsernameAsync(string keyword, string excludeUserId, int limit)
    {
        var clean = (keyword ?? string.Empty).Trim();
        if (clean.Length < 2)
            return new List<User>();

        var safeLimit = Math.Clamp(limit, 1, 20);
        var regex = new BsonRegularExpression(Regex.Escape(clean), "i");
        var fb = Builders<User>.Filter;

        var filter = fb.And(
            fb.Eq(u => u.Status, "ACTIVE"),
            fb.Ne(u => u.Id, excludeUserId),
            fb.Regex(u => u.Username, regex));

        return await _context.Users
            .Find(filter)
            .Sort(Builders<User>.Sort.Ascending(u => u.Username))
            .Limit(safeLimit)
            .ToListAsync();
    }
}
