using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface IRewardTicketRepository
{
    Task<RewardTicket?> GetByIdAsync(string id);
    Task<RewardTicket?> GetByCodeAsync(string code, IClientSessionHandle? session = null);
    Task<RewardTicket?> GetActiveClaimedByUserAsync(string userId, IClientSessionHandle? session = null);
    Task<RewardTicket?> TryClaimNextAvailableAsync(string userId, string username);
    Task<RewardTicket?> TryMarkRedeemedAsync(
        string code,
        string userId,
        string username,
        string itemKey,
        DateTime redeemedAt,
        IClientSessionHandle? session = null);
    Task<RewardTicket> InsertAsync(RewardTicket ticket);
    Task<(List<RewardTicket> Items, long TotalCount)> GetPagedAsync(string? status = null, string? search = null, int page = 1, int limit = 20);
    Task<RewardTicketStatusSummary> GetStatusSummaryAsync();
    Task<bool> TryRevokeAsync(string id, string? revokedByAdminId = null, DateTime? revokedAt = null);
}

