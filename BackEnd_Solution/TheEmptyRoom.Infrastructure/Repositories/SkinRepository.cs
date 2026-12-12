using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Repositories;

public class SkinRepository : ISkinRepository
{
    private readonly MongoDbContext _context;

    private static readonly SortDefinition<Skin> ActiveSkinsSort = Builders<Skin>.Sort
        .Ascending(s => s.SortOrder)
        .Descending(s => s.CreatedAt)
        .Descending(s => s.Id);

    private static readonly SortDefinition<Skin> AdminSkinsSort = Builders<Skin>.Sort
        .Descending(s => s.CreatedAt)
        .Descending(s => s.Id);

    public SkinRepository(MongoDbContext context)
    {
        _context = context;
    }

    public async Task<List<Skin>> GetAllAsync()
    {
        return await _context.Skins
            .Find(_ => true)
            .Sort(AdminSkinsSort)
            .ToListAsync();
    }

    public async Task<List<Skin>> GetActiveAsync()
    {
        return await _context.Skins
            .Find(s => s.Status == "active")
            .Sort(ActiveSkinsSort)
            .ToListAsync();
    }

    public async Task<(List<Skin> Items, long TotalCount)> GetPagedAsync(
        string? status = null,
        string? search = null,
        int page = 1,
        int limit = 50)
    {
        var safePage = Math.Max(1, page);
        var safeLimit = Math.Clamp(limit, 1, 100);

        var filterBuilder = Builders<Skin>.Filter;
        var filters = new List<FilterDefinition<Skin>>();

        if (!string.IsNullOrWhiteSpace(status) &&
            !string.Equals(status.Trim(), "all", StringComparison.OrdinalIgnoreCase))
        {
            var normalizedStatus = status.Trim().ToLowerInvariant();
            filters.Add(filterBuilder.Eq(s => s.Status, normalizedStatus));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var escaped = Regex.Escape(search.Trim());
            var regex = new BsonRegularExpression(escaped, "i");
            filters.Add(filterBuilder.Or(
                filterBuilder.Regex(s => s.Name, regex),
                filterBuilder.Regex(s => s.ItemKey, regex),
                filterBuilder.Regex(s => s.Description, regex)));
        }

        var filter = filters.Count > 0 ? filterBuilder.And(filters) : filterBuilder.Empty;
        var totalCount = await _context.Skins.CountDocumentsAsync(filter);
        var skip = (safePage - 1) * safeLimit;

        var items = await _context.Skins
            .Find(filter)
            .Sort(AdminSkinsSort)
            .Skip(skip)
            .Limit(safeLimit)
            .ToListAsync();

        return (items, totalCount);
    }

    public async Task<(long ActiveCount, long TotalCount)> GetSkinCountsAsync()
    {
        var pipeline = new[]
        {
            new BsonDocument("$group", new BsonDocument
            {
                { "_id", BsonNull.Value },
                { "totalCount", new BsonDocument("$sum", 1) },
                {
                    "activeCount",
                    new BsonDocument("$sum", new BsonDocument("$cond", new BsonArray
                    {
                        new BsonDocument("$eq", new BsonArray
                        {
                            new BsonDocument("$toLower", new BsonDocument("$ifNull", new BsonArray { "$status", "" })),
                            "active"
                        }),
                        1,
                        0
                    }))
                }
            })
        };

        var doc = await _context.Skins.Aggregate<BsonDocument>(pipeline).FirstOrDefaultAsync();
        if (doc == null)
        {
            return (0, 0);
        }

        var activeCount = doc.TryGetValue("activeCount", out var a) ? a.ToInt64() : 0;
        var totalCount = doc.TryGetValue("totalCount", out var t) ? t.ToInt64() : 0;
        return (activeCount, totalCount);
    }

    public async Task<Skin?> GetByIdAsync(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;

        if (ObjectId.TryParse(id, out _))
        {
            return await _context.Skins
                .Find(s => s.Id == id)
                .FirstOrDefaultAsync();
        }

        // Fallback: If not an ObjectId, allow finding by ItemKey (e.g. soldier)
        return await GetByKeyAsync(id);
    }

    private static BsonRegularExpression ExactCaseInsensitiveRegex(string value)
    {
        return new BsonRegularExpression($"^{Regex.Escape(value.Trim())}$", "i");
    }

    public async Task<Skin?> GetByKeyAsync(string itemKey, IClientSessionHandle? session = null)
    {
        if (string.IsNullOrWhiteSpace(itemKey)) return null;

        var filter = Builders<Skin>.Filter.Regex(s => s.ItemKey, ExactCaseInsensitiveRegex(itemKey));
        var query = session is not null
            ? _context.Skins.Find(session, filter)
            : _context.Skins.Find(filter);
        return await query.FirstOrDefaultAsync();
    }

    public async Task<Skin> CreateAsync(Skin skin)
    {
        if (skin.Version <= 0)
            skin.Version = 1;
        await _context.Skins.InsertOneAsync(skin);
        return skin;
    }

    /// <summary>
    /// Atomically updates only catalog fields + UpdatedAt + $inc(Version, 1).
    /// Never overwrites SalesCount or Revenue (prevents Lost-Update during concurrent PayOS webhooks).
    /// </summary>
    public async Task<Skin?> UpdateCatalogFieldsAsync(string id, SkinCatalogUpdate update)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;

        var now = DateTime.UtcNow;
        var updates = new List<UpdateDefinition<Skin>>
        {
            Builders<Skin>.Update.Set(s => s.UpdatedAt, now),
            Builders<Skin>.Update.Inc(s => s.Version, 1L)
        };

        if (!string.IsNullOrWhiteSpace(update.Name))
            updates.Add(Builders<Skin>.Update.Set(s => s.Name, update.Name));

        if (!string.IsNullOrWhiteSpace(update.Category))
            updates.Add(Builders<Skin>.Update.Set(s => s.Category, update.Category));

        if (update.Price.HasValue)
            updates.Add(Builders<Skin>.Update.Set(s => s.Price, update.Price.Value));

        if (!string.IsNullOrWhiteSpace(update.Description))
            updates.Add(Builders<Skin>.Update.Set(s => s.Description, update.Description));

        if (update.ImageUrls != null)
            updates.Add(Builders<Skin>.Update.Set(s => s.ImageUrls, update.ImageUrls));

        if (update.ImageUrl != null)
            updates.Add(Builders<Skin>.Update.Set(s => s.ImageUrl, update.ImageUrl));

        if (update.ImagePlaceholderText != null)
            updates.Add(Builders<Skin>.Update.Set(s => s.ImagePlaceholderText, update.ImagePlaceholderText));

        if (!string.IsNullOrWhiteSpace(update.Status))
            updates.Add(Builders<Skin>.Update.Set(s => s.Status, update.Status.Trim().ToLowerInvariant()));

        if (update.SortOrder.HasValue)
            updates.Add(Builders<Skin>.Update.Set(s => s.SortOrder, update.SortOrder.Value));

        var filter = Builders<Skin>.Filter.Eq(s => s.Id, id);
        var options = new FindOneAndUpdateOptions<Skin>
        {
            ReturnDocument = ReturnDocument.After
        };

        return await _context.Skins.FindOneAndUpdateAsync(
            filter,
            Builders<Skin>.Update.Combine(updates),
            options);
    }

    /// <summary>
    /// Atomically updates only Status + UpdatedAt + $inc(Version, 1) via UpdateOneAsync.
    /// </summary>
    public async Task<bool> UpdateStatusAsync(string id, string status, DateTime updatedAt)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;

        var filter = Builders<Skin>.Filter.Eq(s => s.Id, id);
        var update = Builders<Skin>.Update
            .Set(s => s.Status, status.Trim().ToLowerInvariant())
            .Set(s => s.UpdatedAt, updatedAt)
            .Inc(s => s.Version, 1L);

        var result = await _context.Skins.UpdateOneAsync(filter, update);
        return result.MatchedCount > 0;
    }

    public async Task DeleteAsync(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        await _context.Skins.DeleteOneAsync(s => s.Id == id);
    }

    public async Task IncrementSalesAsync(string itemKey, decimal amount, IClientSessionHandle? session = null)
    {
        var filter = Builders<Skin>.Filter.Regex(s => s.ItemKey, ExactCaseInsensitiveRegex(itemKey));
        // Do NOT mutate UpdatedAt or Version here: those track catalog/admin content changes for checkout OCC.
        var update = Builders<Skin>.Update
            .Inc(s => s.SalesCount, 1)
            .Inc(s => s.Revenue, amount);

        if (session is not null)
        {
            await _context.Skins.UpdateOneAsync(session, filter, update);
        }
        else
        {
            await _context.Skins.UpdateOneAsync(filter, update);
        }
    }
}
