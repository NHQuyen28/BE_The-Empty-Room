using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace TheEmptyRoom.Infrastructure.Models;

public static class PaymentStatus
{
    public const string Pending = "pending";
    public const string Paid = "success";
    public const string Cancelled = "cancel";
    public const string Failed = "failed";

    // Legacy support
    public const string LegacyPending = "Pending";
    public const string LegacyPaid = "Paid";
    public const string LegacyCancelled = "Cancelled";
    public const string LegacyFailed = "Failed";

    public static readonly string[] PendingValues = { Pending, LegacyPending };

    public static bool IsSuccess(string? status) =>
        string.Equals(status, Paid, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(status, LegacyPaid, StringComparison.OrdinalIgnoreCase);

    public static bool IsPending(string? status) =>
        string.Equals(status, Pending, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(status, LegacyPending, StringComparison.OrdinalIgnoreCase);

    public static bool IsCancelled(string? status) =>
        string.Equals(status, Cancelled, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(status, LegacyCancelled, StringComparison.OrdinalIgnoreCase);

    public static bool IsFailed(string? status) =>
        string.Equals(status, Failed, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(status, LegacyFailed, StringComparison.OrdinalIgnoreCase);

    public static bool IsTerminal(string? status) =>
        IsSuccess(status) || IsCancelled(status) || IsFailed(status);
}

[BsonIgnoreExtraElements]
public class Payment
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonRepresentation(BsonType.ObjectId)]
    [BsonElement("userId")]
    public string UserId { get; set; } = string.Empty;

    [BsonElement("UserId")]
    [BsonRepresentation(BsonType.ObjectId)]
    [BsonIgnoreIfNull]
    private string? LegacyUserId
    {
        get => null;
        set { if (!string.IsNullOrEmpty(value) && string.IsNullOrEmpty(UserId)) UserId = value; }
    }

    [BsonElement("username")]
    public string Username { get; set; } = string.Empty;

    [BsonElement("userEmail")]
    public string UserEmail { get; set; } = string.Empty;

    [BsonElement("itemKey")]
    public string ItemKey { get; set; } = string.Empty;

    [BsonElement("itemName")]
    public string ItemName { get; set; } = string.Empty;

    [BsonElement("skinVersion")]
    [BsonIgnoreIfNull]
    public long? SkinVersion { get; set; }

    [BsonElement("orderCode")]
    public long OrderCode { get; set; }

    [BsonElement("OrderCode")]
    [BsonIgnoreIfNull]
    private long? LegacyOrderCode
    {
        get => null;
        set { if (value.HasValue && OrderCode == 0) OrderCode = value.Value; }
    }

    [BsonElement("amount")]
    [BsonRepresentation(BsonType.Decimal128)]
    public decimal Amount { get; set; }

    [BsonElement("Amount")]
    [BsonRepresentation(BsonType.Decimal128)]
    [BsonIgnoreIfNull]
    private decimal? LegacyAmount
    {
        get => null;
        set { if (value.HasValue && Amount == 0) Amount = value.Value; }
    }

    [BsonElement("paymentGateway")]
    public string PaymentGateway { get; set; } = "PayOS";

    [BsonElement("description")]
    public string Description { get; set; } = string.Empty;

    [BsonElement("Description")]
    [BsonIgnoreIfNull]
    private string? LegacyDescription
    {
        get => null;
        set { if (!string.IsNullOrEmpty(value) && string.IsNullOrEmpty(Description)) Description = value; }
    }

    [BsonElement("checkoutUrl")]
    public string CheckoutUrl { get; set; } = string.Empty;

    [BsonElement("CheckoutUrl")]
    [BsonIgnoreIfNull]
    private string? LegacyCheckoutUrl
    {
        get => null;
        set { if (!string.IsNullOrEmpty(value) && string.IsNullOrEmpty(CheckoutUrl)) CheckoutUrl = value; }
    }

    [BsonElement("qrCode")]
    public string? QrCode { get; set; }

    [BsonElement("paymentLinkId")]
    public string? PaymentLinkId { get; set; }

    [BsonElement("PaymentLinkId")]
    [BsonIgnoreIfNull]
    private string? LegacyPaymentLinkId
    {
        get => null;
        set { if (!string.IsNullOrEmpty(value) && string.IsNullOrEmpty(PaymentLinkId)) PaymentLinkId = value; }
    }

    [BsonElement("status")]
    public string Status { get; set; } = PaymentStatus.Pending;

    [BsonElement("Status")]
    [BsonIgnoreIfNull]
    private string? LegacyStatus
    {
        get => null;
        set
        {
            if (!string.IsNullOrEmpty(value))
            {
                if (string.Equals(value, "Paid", StringComparison.OrdinalIgnoreCase))
                    Status = PaymentStatus.Paid;
                else if (string.Equals(value, "Cancelled", StringComparison.OrdinalIgnoreCase))
                    Status = PaymentStatus.Cancelled;
                else if (string.Equals(value, "Failed", StringComparison.OrdinalIgnoreCase))
                    Status = PaymentStatus.Failed;
                else
                    Status = value.ToLowerInvariant();
            }
        }
    }

    [BsonElement("transactionRef")]
    public string? TransactionRef { get; set; }

    [BsonElement("Reference")]
    [BsonIgnoreIfNull]
    private string? LegacyReference
    {
        get => null;
        set { if (!string.IsNullOrEmpty(value) && string.IsNullOrEmpty(TransactionRef)) TransactionRef = value; }
    }

    public static readonly TimeSpan PendingDuration = TimeSpan.FromMinutes(5);

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("CreatedAt")]
    [BsonIgnoreIfNull]
    private DateTime? LegacyCreatedAt
    {
        get => null;
        set { if (value.HasValue && CreatedAt == default) CreatedAt = value.Value; }
    }

    [BsonElement("expiryTime")]
    public DateTime? ExpiryTime { get; set; }

    [BsonElement("ExpiryTime")]
    [BsonIgnoreIfNull]
    private DateTime? LegacyExpiryTime
    {
        get => null;
        set { if (value.HasValue && !ExpiryTime.HasValue) ExpiryTime = value.Value; }
    }

    public DateTime GetEffectiveExpiryTime() => ExpiryTime ?? CreatedAt.Add(PendingDuration);

    public bool IsExpired(DateTime? utcNow = null) => (utcNow ?? DateTime.UtcNow) >= GetEffectiveExpiryTime();

    [BsonElement("paidAt")]
    public DateTime? PaidAt { get; set; }

    [BsonElement("PaidAt")]
    [BsonIgnoreIfNull]
    private DateTime? LegacyPaidAt
    {
        get => null;
        set { if (value.HasValue && !PaidAt.HasValue) PaidAt = value.Value; }
    }

    [BsonElement("note")]
    public string? Note { get; set; }
}
