using PayOS.Models.V2.PaymentRequests;
using PayOS.Models.Webhooks;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface IPayOSPaymentService
{
    bool IsConfigured { get; }
    Task<CreatePaymentLinkResponse> CreateAsync(string userId, string itemKey, decimal? expectedAmount = null, DateTime? expectedUpdatedAt = null, long? expectedVersion = null);
    Task<PaymentStatusResult?> GetStatusAsync(string userId, long orderCode, bool isAdmin = false);
    Task<bool> ProcessWebhookAsync(Webhook webhook);
    Task<bool> CancelPayOSLinkAsync(long orderCode, string? reason = null);
}

public sealed class PaymentStatusResult
{
    public long OrderCode { get; init; }
    public decimal Amount { get; init; }
    public string CheckoutUrl { get; init; } = string.Empty;
    public string? QrCode { get; init; }
    public string Status { get; init; } = string.Empty;
    public DateTime CreatedAt { get; init; }
    public DateTime? ExpiryTime { get; init; }
    public DateTime? PaidAt { get; init; }
    public string? Note { get; init; }
}