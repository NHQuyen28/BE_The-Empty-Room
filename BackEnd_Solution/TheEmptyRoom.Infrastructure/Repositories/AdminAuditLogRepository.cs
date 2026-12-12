using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Repositories;

public class AdminAuditLogRepository : IAdminAuditLogRepository
{
    private readonly MongoDbContext _context;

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
        var sort = Builders<AdminAuditLog>.Sort
            .Descending(l => l.CreatedAt)
            .Descending(l => l.Id);

        return await _context.AdminAuditLogs
            .Find(l => l.TargetUserId == targetUserId)
            .Sort(sort)
            .Limit(limit)
            .ToListAsync();
    }

    public async Task<List<AdminAuditLog>> GetRecentAsync(int limit = 50)
    {
        var sort = Builders<AdminAuditLog>.Sort
            .Descending(l => l.CreatedAt)
            .Descending(l => l.Id);

        return await _context.AdminAuditLogs
            .Find(_ => true)
            .Sort(sort)
            .Limit(limit)
            .ToListAsync();
    }
}

