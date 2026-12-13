using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface IAdminAuditLogRepository
{
    Task CreateAsync(AdminAuditLog log);
    Task<List<AdminAuditLog>> GetByTargetUserIdAsync(string targetUserId, int limit = 50);
    Task<List<AdminAuditLog>> GetRecentAsync(int limit = 50);
    Task<(List<AdminAuditLog> Items, long TotalCount)> GetPagedAsync(
        string? action = null,
        string? adminId = null,
        string? targetId = null,
        DateTime? fromUtc = null,
        DateTime? toUtc = null,
        int page = 1,
        int limit = 20);
}
