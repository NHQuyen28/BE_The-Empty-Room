using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Repositories;

public class NewsRepository : INewsRepository
{
    private readonly MongoDbContext _context;

    private static readonly SortDefinition<NewsPost> DefaultNewsSort = Builders<NewsPost>.Sort
        .Descending(n => n.Pinned)
        .Descending(n => n.CreatedAt)
        .Descending(n => n.Id);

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

        return await _context.NewsPosts
            .Find(filter)
            .Sort(DefaultNewsSort)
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

    private static FilterDefinition<NewsPost> BuildAdminFilter(string? category, string? status, string? search)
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
            var escapedSearch = Regex.Escape(search.Trim());
            var regex = new BsonRegularExpression(escapedSearch, "i");
            var searchFilter = filterBuilder.Or(
                filterBuilder.Regex(n => n.Title, regex),
                filterBuilder.Regex(n => n.Summary, regex),
                filterBuilder.Regex(n => n.Author, regex)
            );
            filters.Add(searchFilter);
        }

        return filters.Count > 0 ? filterBuilder.And(filters) : filterBuilder.Empty;
    }

    public async Task<List<NewsPost>> GetAllAsync(string? category = null, string? status = null, string? search = null)
    {
        var combinedFilter = BuildAdminFilter(category, status, search);

        return await _context.NewsPosts
            .Find(combinedFilter)
            .Sort(DefaultNewsSort)
            .ToListAsync();
    }

    public async Task<(List<NewsPost> Items, long TotalCount)> GetPagedAsync(
        string? category = null,
        string? status = null,
        string? search = null,
        int page = 1,
        int limit = 50)
    {
        var safePage = Math.Max(1, page);
        var safeLimit = Math.Clamp(limit, 1, 100);
        var combinedFilter = BuildAdminFilter(category, status, search);

        var totalCount = await _context.NewsPosts.CountDocumentsAsync(combinedFilter);
        var items = await _context.NewsPosts
            .Find(combinedFilter)
            .Sort(DefaultNewsSort)
            .Skip((safePage - 1) * safeLimit)
            .Limit(safeLimit)
            .ToListAsync();

        return (items, totalCount);
    }

    public async Task<NewsPost> CreateAsync(NewsPost newsPost)
    {
        newsPost.CreatedAt = DateTime.UtcNow;
        newsPost.UpdatedAt = DateTime.UtcNow;
        await _context.NewsPosts.InsertOneAsync(newsPost);
        return newsPost;
    }

    /// <summary>
    /// Atomically updates only editorial content fields via UpdateOneAsync.
    /// Never overwrites ViewsCount or CreatedAt (prevents Lost-Update during concurrent readers).
    /// </summary>
    public async Task<bool> UpdateAsync(NewsPost newsPost)
    {
        if (string.IsNullOrWhiteSpace(newsPost.Id) || !ObjectId.TryParse(newsPost.Id, out _))
        {
            return false;
        }

        var now = DateTime.UtcNow;
        newsPost.UpdatedAt = now;

        var update = Builders<NewsPost>.Update
            .Set(n => n.Title, newsPost.Title)
            .Set(n => n.Category, newsPost.Category)
            .Set(n => n.Author, newsPost.Author)
            .Set(n => n.AuthorRole, newsPost.AuthorRole)
            .Set(n => n.Summary, newsPost.Summary)
            .Set(n => n.BodyText, newsPost.BodyText)
            .Set(n => n.ImageUrl, newsPost.ImageUrl)
            .Set(n => n.Status, newsPost.Status)
            .Set(n => n.Pinned, newsPost.Pinned)
            .Set(n => n.UpdatedAt, now);

        var result = await _context.NewsPosts.UpdateOneAsync(
            n => n.Id == newsPost.Id,
            update
        );

        return result.MatchedCount > 0;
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
