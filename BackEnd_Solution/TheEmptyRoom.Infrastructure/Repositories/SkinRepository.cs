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

    public SkinRepository(MongoDbContext context)
    {
        _context = context;
    }

    public async Task<List<Skin>> GetAllAsync()
    {
        return await _context.Skins.Find(_ => true).ToListAsync();
    }

    public async Task<List<Skin>> GetActiveAsync()
    {
        return await _context.Skins
            .Find(s => s.Status == "active")
            .ToListAsync();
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

        // Fallback: If not an ObjectId, allow finding by ItemKey (e.g. SKIN_PRIME_GOLD)
        return await GetByKeyAsync(id);
    }

    private static BsonRegularExpression ExactCaseInsensitiveRegex(string value)
    {
        return new BsonRegularExpression($"^{Regex.Escape(value.Trim())}$", "i");
    }

    public async Task<Skin?> GetByKeyAsync(string itemKey)
    {
        if (string.IsNullOrWhiteSpace(itemKey)) return null;

        var filter = Builders<Skin>.Filter.Regex(s => s.ItemKey, ExactCaseInsensitiveRegex(itemKey));
        return await _context.Skins
            .Find(filter)
            .FirstOrDefaultAsync();
    }

    public async Task<Skin> CreateAsync(Skin skin)
    {
        await _context.Skins.InsertOneAsync(skin);
        return skin;
    }

    public async Task UpdateAsync(Skin skin)
    {
        skin.UpdatedAt = DateTime.UtcNow;
        await _context.Skins.ReplaceOneAsync(s => s.Id == skin.Id, skin);
    }

    public async Task DeleteAsync(string id)
    {
        await _context.Skins.DeleteOneAsync(s => s.Id == id);
    }

    public async Task IncrementSalesAsync(string itemKey, decimal amount)
    {
        var filter = Builders<Skin>.Filter.Regex(s => s.ItemKey, ExactCaseInsensitiveRegex(itemKey));
        var update = Builders<Skin>.Update
            .Inc(s => s.SalesCount, 1)
            .Inc(s => s.Revenue, amount)
            .Set(s => s.UpdatedAt, DateTime.UtcNow);

        await _context.Skins.UpdateOneAsync(filter, update);
    }
}
