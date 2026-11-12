using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface IPaymentRepository
{
    Task<Payment> CreateAsync(Payment payment);
    Task<Payment?> GetByOrderCodeAsync(long orderCode);
    Task<Payment?> GetByOrderCodeForUserAsync(long orderCode, string userId);
    Task<bool> MarkPaidAsync(long orderCode, string? reference);
    Task<bool> UpdateCheckoutDetailsAsync(long orderCode, string checkoutUrl, string? paymentLinkId);
    Task<bool> UpdateStatusAsync(long orderCode, string status);
}