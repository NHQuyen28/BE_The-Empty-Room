using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface IPaymentRepository
{
    Task<Payment> CreateAsync(Payment payment, IClientSessionHandle? session = null);
    Task<Payment?> GetByIdAsync(string id);
    Task<Payment?> GetByOrderCodeAsync(long orderCode, IClientSessionHandle? session = null);
    Task<Payment?> GetByOrderCodeForUserAsync(long orderCode, string userId);
    Task<Payment?> GetActivePendingByUserAndItemAsync(string userId, string itemKey, DateTime utcNow, IClientSessionHandle? session = null);
    Task<List<Payment>> GetByUserIdAsync(string userId);
    Task<(List<Payment> Items, long TotalCount)> GetByUserIdPagedAsync(string userId, int page, int limit);
    Task<bool> MarkPaidAsync(long orderCode, string? reference, string? note = null, IClientSessionHandle? session = null);
    Task<bool> MarkFailedAsync(long orderCode, string? note = null, IClientSessionHandle? session = null);
    Task<bool> ExpireIfPastDueAsync(long orderCode, DateTime utcNow, IClientSessionHandle? session = null);
    Task<long> ExpirePendingPaymentsAsync(DateTime utcNow, CancellationToken cancellationToken = default);
    Task<bool> UpdateCheckoutDetailsAsync(long orderCode, string checkoutUrl, string? paymentLinkId, string? qrCode = null);
    Task<bool> UpdateStatusAsync(long orderCode, string status);
    Task<bool> CancelOrderAsync(string idOrOrderCode, string? note = null);
    Task<(List<Payment> Items, long TotalCount)> GetOrdersAsync(int page, int limit, string? search = null, string? status = null);
    Task<List<Payment>> GetRecentPaymentsAsync(int limit);
    Task<List<Payment>> GetAllPaymentsAsync();
    Task<PaymentAggregateStats> GetStoreStatsAsync();
    Task<Dictionary<string, decimal>> GetDailyRevenueAsync(DateTime startUtc, string timeZoneOffset = "+07:00");
}
