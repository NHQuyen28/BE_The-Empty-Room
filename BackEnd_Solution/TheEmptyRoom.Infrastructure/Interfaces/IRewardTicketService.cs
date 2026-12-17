using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface IRewardTicketService
{
    Task<RewardTicketClaimResult> ClaimTicketAsync(string userId, string username);
    Task<RewardTicketMyKeyResult> GetMyKeyAsync(string userId);
    Task<RewardTicketRedeemResult> RedeemTicketAsync(string userId, string username, string code, string itemKey);
    Task<RewardTicketGenerateResult> GenerateTicketsAsync(string adminId, string adminUsername, int quantity, string? note);
    Task<RewardTicketAdminPageResult> GetAdminTicketsAsync(string? status, string? search, int page, int limit);
    Task<RewardTicket> RevokeTicketAsync(string adminId, string adminUsername, string ticketId);
    Task<RewardTicketBulkRevokeResult> BulkRevokeTicketsAsync(string adminId, string adminUsername, IReadOnlyCollection<string>? ticketIds, string? reason = null);
    Task<RewardTicketBatchRevokeResult> RevokeBatchAsync(string adminId, string adminUsername, string batchId, string? reason = null);
}

