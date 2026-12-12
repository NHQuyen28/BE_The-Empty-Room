using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface IAdminAuditLogRepository
{
    Task CreateAsync(AdminAuditLog log);
    Task<List<AdminAuditLog>> GetByTargetUserIdAsync(string targetUserId, int limit = 50);
    Task<List<AdminAuditLog>> GetRecentAsync(int limit = 50);
}

