using MongoDB.Bson;
using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Repositories;

public class NewsRepository : INewsRepository
{
    private readonly MongoDbContext _context;

    public NewsRepository(MongoDbContext context)
    {
        _context = context;
    }

    public async Task<List<NewsPost>> GetPublishedAsync(string? category = null)
    {
        var filterBuilder = Builders<NewsPost>.Filter;
        var filter = filterBuilder.Eq(n => n.Status, "published");

        if (!string.IsNullOrWhiteSpace(category) && !string.Equals(category, "all", StringComparison.OrdinalIgnoreCase))
        {
            filter &= filterBuilder.Eq(n => n.Category, category.Trim().ToLowerInvariant());
        }

        var sort = Builders<NewsPost>.Sort
            .Descending(n => n.Pinned)
            .Descending(n => n.CreatedAt);

        return await _context.NewsPosts
            .Find(filter)
            .Sort(sort)
            .ToListAsync();
    }

    public async Task<NewsPost?> GetPublishedByIdAndIncrementViewsAsync(string id)
    {
        if (!ObjectId.TryParse(id, out _))
        {
            return null;
        }

        var filter = Builders<NewsPost>.Filter.And(
            Builders<NewsPost>.Filter.Eq(n => n.Id, id),
            Builders<NewsPost>.Filter.Eq(n => n.Status, "published")
        );

        var update = Builders<NewsPost>.Update.Inc(n => n.ViewsCount, 1);

        return await _context.NewsPosts.FindOneAndUpdateAsync(
            filter,
            update,
            new FindOneAndUpdateOptions<NewsPost>
            {
                ReturnDocument = ReturnDocument.After
            }
        );
    }

    public async Task<NewsPost?> GetByIdAsync(string id)
    {
        if (!ObjectId.TryParse(id, out _))
        {
            return null;
        }

        return await _context.NewsPosts
            .Find(n => n.Id == id)
            .FirstOrDefaultAsync();
    }

    public async Task<List<NewsPost>> GetAllAsync(string? category = null, string? status = null, string? search = null)
    {
        var filterBuilder = Builders<NewsPost>.Filter;
        var filters = new List<FilterDefinition<NewsPost>>();

        if (!string.IsNullOrWhiteSpace(category) && !string.Equals(category, "all", StringComparison.OrdinalIgnoreCase))
        {
            filters.Add(filterBuilder.Eq(n => n.Category, category.Trim().ToLowerInvariant()));
        }

        if (!string.IsNullOrWhiteSpace(status) && !string.Equals(status, "all", StringComparison.OrdinalIgnoreCase))
        {
            filters.Add(filterBuilder.Eq(n => n.Status, status.Trim().ToLowerInvariant()));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var cleanSearch = search.Trim();
            var searchFilter = filterBuilder.Or(
                filterBuilder.Regex(n => n.Title, new BsonRegularExpression(cleanSearch, "i")),
                filterBuilder.Regex(n => n.Summary, new BsonRegularExpression(cleanSearch, "i")),
                filterBuilder.Regex(n => n.Author, new BsonRegularExpression(cleanSearch, "i"))
            );
            filters.Add(searchFilter);
        }

        var combinedFilter = filters.Count > 0 ? filterBuilder.And(filters) : filterBuilder.Empty;

        var sort = Builders<NewsPost>.Sort
            .Descending(n => n.Pinned)
            .Descending(n => n.CreatedAt);

        return await _context.NewsPosts
            .Find(combinedFilter)
            .Sort(sort)
            .ToListAsync();
    }

    public async Task<NewsPost> CreateAsync(NewsPost newsPost)
    {
        newsPost.CreatedAt = DateTime.UtcNow;
        newsPost.UpdatedAt = DateTime.UtcNow;
        await _context.NewsPosts.InsertOneAsync(newsPost);
        return newsPost;
    }

    public async Task<bool> UpdateAsync(NewsPost newsPost)
    {
        if (string.IsNullOrWhiteSpace(newsPost.Id))
        {
            return false;
        }

        newsPost.UpdatedAt = DateTime.UtcNow;

        var result = await _context.NewsPosts.ReplaceOneAsync(
            n => n.Id == newsPost.Id,
            newsPost
        );

        return result.ModifiedCount > 0;
    }

    public async Task<bool> UpdatePinStatusAsync(string id, bool pinned)
    {
        if (!ObjectId.TryParse(id, out _))
        {
            return false;
        }

        var update = Builders<NewsPost>.Update
            .Set(n => n.Pinned, pinned)
            .Set(n => n.UpdatedAt, DateTime.UtcNow);

        var result = await _context.NewsPosts.UpdateOneAsync(
            n => n.Id == id,
            update
        );

        return result.ModifiedCount > 0;
    }

    public async Task<bool> UpdateStatusAsync(string id, string status)
    {
        if (!ObjectId.TryParse(id, out _))
        {
            return false;
        }

        var update = Builders<NewsPost>.Update
            .Set(n => n.Status, status.Trim().ToLowerInvariant())
            .Set(n => n.UpdatedAt, DateTime.UtcNow);

        var result = await _context.NewsPosts.UpdateOneAsync(
            n => n.Id == id,
            update
        );

        return result.ModifiedCount > 0;
    }

    public async Task<bool> DeleteAsync(string id)
    {
        if (!ObjectId.TryParse(id, out _))
        {
            return false;
        }

        var result = await _context.NewsPosts.DeleteOneAsync(n => n.Id == id);
        return result.DeletedCount > 0;
    }
}
