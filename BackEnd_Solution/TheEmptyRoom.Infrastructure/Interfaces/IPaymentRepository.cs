using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface IPaymentRepository
{
    Task<Payment> CreateAsync(Payment payment);
    Task<Payment?> GetByIdAsync(string id);
    Task<Payment?> GetByOrderCodeAsync(long orderCode);
    Task<Payment?> GetByOrderCodeForUserAsync(long orderCode, string userId);
    Task<List<Payment>> GetByUserIdAsync(string userId);
    Task<bool> MarkPaidAsync(long orderCode, string? reference);
    Task<bool> UpdateCheckoutDetailsAsync(long orderCode, string checkoutUrl, string? paymentLinkId, string? qrCode = null);
    Task<bool> UpdateStatusAsync(long orderCode, string status);
    Task<bool> CancelOrderAsync(string idOrOrderCode, string? note = null);
    Task<(List<Payment> Items, long TotalCount)> GetOrdersAsync(int page, int limit, string? search = null, string? status = null);
    Task<List<Payment>> GetRecentPaymentsAsync(int limit);
    Task<List<Payment>> GetAllPaymentsAsync();
}
