using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Repositories;

public class AdminAuditLogRepository : IAdminAuditLogRepository
{
    private readonly MongoDbContext _context;

    private static readonly SortDefinition<AdminAuditLog> DefaultSort = Builders<AdminAuditLog>.Sort
        .Descending(l => l.CreatedAt)
        .Descending(l => l.Id);

    public AdminAuditLogRepository(MongoDbContext context)
    {
        _context = context;
    }

    public async Task CreateAsync(AdminAuditLog log)
    {
        if (log.CreatedAt == default)
        {
            log.CreatedAt = DateTime.UtcNow;
        }

        await _context.AdminAuditLogs.InsertOneAsync(log);
    }

    public async Task<List<AdminAuditLog>> GetByTargetUserIdAsync(string targetUserId, int limit = 50)
    {
        return await _context.AdminAuditLogs
            .Find(l => l.TargetUserId == targetUserId)
            .Sort(DefaultSort)
            .Limit(limit)
            .ToListAsync();
    }

    public async Task<List<AdminAuditLog>> GetRecentAsync(int limit = 50)
    {
        return await _context.AdminAuditLogs
            .Find(_ => true)
            .Sort(DefaultSort)
            .Limit(limit)
            .ToListAsync();
    }

    public async Task<(List<AdminAuditLog> Items, long TotalCount)> GetPagedAsync(
        string? action = null,
        string? adminId = null,
        string? targetId = null,
        DateTime? fromUtc = null,
        DateTime? toUtc = null,
        int page = 1,
        int limit = 20)
    {
        var safePage = Math.Max(1, page);
        var safeLimit = Math.Clamp(limit, 1, 100);

        var fb = Builders<AdminAuditLog>.Filter;
        var filters = new List<FilterDefinition<AdminAuditLog>>();

        if (!string.IsNullOrWhiteSpace(action) &&
            !string.Equals(action.Trim(), "all", StringComparison.OrdinalIgnoreCase))
        {
            filters.Add(fb.Eq(l => l.Action, action.Trim().ToUpperInvariant()));
        }

        if (!string.IsNullOrWhiteSpace(adminId))
        {
            filters.Add(fb.Eq(l => l.AdminId, adminId.Trim()));
        }

        if (!string.IsNullOrWhiteSpace(targetId))
        {
            filters.Add(fb.Eq(l => l.TargetUserId, targetId.Trim()));
        }

        if (fromUtc.HasValue)
        {
            filters.Add(fb.Gte(l => l.CreatedAt, fromUtc.Value.ToUniversalTime()));
        }

        if (toUtc.HasValue)
        {
            filters.Add(fb.Lte(l => l.CreatedAt, toUtc.Value.ToUniversalTime()));
        }

        var filter = filters.Count > 0 ? fb.And(filters) : fb.Empty;
        var totalCount = await _context.AdminAuditLogs.CountDocumentsAsync(filter);
        var items = await _context.AdminAuditLogs
            .Find(filter)
            .Sort(DefaultSort)
            .Skip((safePage - 1) * safeLimit)
            .Limit(safeLimit)
            .ToListAsync();

        return (items, totalCount);
    }
}
