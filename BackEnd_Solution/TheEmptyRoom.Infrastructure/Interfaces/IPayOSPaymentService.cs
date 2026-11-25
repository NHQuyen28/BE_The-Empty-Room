using PayOS.Models.V2.PaymentRequests;
using PayOS.Models.Webhooks;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface IPayOSPaymentService
{
    bool IsConfigured { get; }
    Task<CreatePaymentLinkResponse> CreateAsync(string userId, string itemKey);
    Task<PaymentStatusResult?> GetStatusAsync(string userId, long orderCode, bool isAdmin = false);
    Task<bool> ProcessWebhookAsync(Webhook webhook);
}

public sealed class PaymentStatusResult
{
    public long OrderCode { get; init; }
    public decimal Amount { get; init; }
    public string CheckoutUrl { get; init; } = string.Empty;
    public string? QrCode { get; init; }
    public string Status { get; init; } = string.Empty;
    public DateTime? PaidAt { get; init; }
}