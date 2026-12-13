using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace TheEmptyRoom.Infrastructure.Models;

[BsonIgnoreExtraElements]
public class PaymentReconciliation
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonElement("orderCode")]
    public long OrderCode { get; set; }

    [BsonElement("userId")]
    public string UserId { get; set; } = string.Empty;

    [BsonElement("itemKey")]
    public string ItemKey { get; set; } = string.Empty;

    [BsonElement("amount")]
    [BsonRepresentation(BsonType.Decimal128)]
    public decimal Amount { get; set; }

    [BsonElement("rawStatus")]
    public string RawStatus { get; set; } = string.Empty;

    [BsonElement("webhookPayloadSummary")]
    public string WebhookPayloadSummary { get; set; } = string.Empty;

    [BsonElement("needsManualReview")]
    public bool NeedsManualReview { get; set; } = true;

    [BsonElement("resolutionType")]
    [BsonIgnoreIfNull]
    public string? ResolutionType { get; set; } // "GRANT_SKIN" | "REFUNDED"

    [BsonElement("resolutionNote")]
    [BsonIgnoreIfNull]
    public string? ResolutionNote { get; set; }

    [BsonElement("resolvedByAdminId")]
    [BsonIgnoreIfNull]
    public string? ResolvedByAdminId { get; set; }

    [BsonElement("resolvedByAdminUsername")]
    [BsonIgnoreIfNull]
    public string? ResolvedByAdminUsername { get; set; }

    [BsonElement("resolvedAt")]
    [BsonIgnoreIfNull]
    public DateTime? ResolvedAt { get; set; }

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class PendingPaymentExistsException : InvalidOperationException
{
    public long ExistingOrderCode { get; }
    public string CheckoutUrl { get; }
    public DateTime? ExpiryTime { get; }

    public PendingPaymentExistsException(long existingOrderCode, string checkoutUrl, DateTime? expiryTime)
        : base($"Bạn đã có một đơn hàng đang chờ thanh toán (#{existingOrderCode}) cho vật phẩm này. Vui lòng hoàn tất hoặc chờ đơn cũ hết hạn.")
    {
        ExistingOrderCode = existingOrderCode;
        CheckoutUrl = checkoutUrl;
        ExpiryTime = expiryTime;
    }
}

