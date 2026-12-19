using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface IRewardTicketRepository
{
    Task<RewardTicket?> GetByIdAsync(string id, IClientSessionHandle? session = null);
    Task<RewardTicket?> GetByCodeAsync(string code, IClientSessionHandle? session = null);
    Task<RewardTicket?> GetActiveClaimedByUserAsync(string userId, IClientSessionHandle? session = null);
    Task<List<RewardTicket>> GetAllActiveClaimedByUserAsync(string userId, IClientSessionHandle? session = null);
    Task<RewardTicket?> TryClaimNextAvailableAsync(string userId, string username);
    Task<RewardTicket?> TryTransferOwnershipAsync(
        string? ticketId,
        string? code,
        string fromUserId,
        string fromUsername,
        string toUserId,
        string toUsername,
        DateTime transferredAt,
        IClientSessionHandle? session = null);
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
    Task<bool> TryRevokeAsync(string id, string? revokedByAdminId = null, DateTime? revokedAt = null, string? revokeReason = null);
    Task<long> RevokeManyByIdsAsync(IReadOnlyCollection<string> ids, string? revokedByAdminId, DateTime revokedAt, string? revokeReason = null);
    Task<RewardTicketStatusSummary> GetStatusSummaryByIdsAsync(IReadOnlyCollection<string> ids);
    Task<long> RevokeByBatchIdAsync(string batchId, string? revokedByAdminId, DateTime revokedAt, string? revokeReason = null);
    Task<RewardTicketStatusSummary> GetStatusSummaryByBatchIdAsync(string batchId);
}

