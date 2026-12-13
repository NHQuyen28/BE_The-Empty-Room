using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface IPaymentReconciliationRepository
{
    Task<PaymentReconciliation> CreateAsync(PaymentReconciliation record);
    Task<PaymentReconciliation?> GetByIdAsync(string id, IClientSessionHandle? session = null);
    Task<List<PaymentReconciliation>> GetPendingReviewsAsync(int limit = 50);
    Task<(List<PaymentReconciliation> Items, long TotalCount, long PendingReviewCount)> GetPagedAsync(
        bool? needsManualReview = null,
        string? search = null,
        int page = 1,
        int limit = 20);
    Task<PaymentReconciliation?> TryResolveAsync(
        string id,
        string resolutionType,
        string resolutionNote,
        string adminId,
        string adminUsername,
        DateTime resolvedAt,
        IClientSessionHandle? session = null);
}
