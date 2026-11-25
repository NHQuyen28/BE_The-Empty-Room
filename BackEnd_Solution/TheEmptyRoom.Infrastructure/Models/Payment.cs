using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace TheEmptyRoom.Infrastructure.Models;

public static class PaymentStatus
{
    public const string Pending = "pending";
    public const string Paid = "success";
    public const string Cancelled = "cancel";

    // Legacy support
    public const string LegacyPending = "Pending";
    public const string LegacyPaid = "Paid";
    public const string LegacyCancelled = "Cancelled";

    public static bool IsSuccess(string? status) =>
        string.Equals(status, Paid, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(status, LegacyPaid, StringComparison.OrdinalIgnoreCase);

    public static bool IsPending(string? status) =>
        string.Equals(status, Pending, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(status, LegacyPending, StringComparison.OrdinalIgnoreCase);

    public static bool IsCancelled(string? status) =>
        string.Equals(status, Cancelled, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(status, LegacyCancelled, StringComparison.OrdinalIgnoreCase);
}

public class Payment
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonRepresentation(BsonType.ObjectId)]
    [BsonElement("userId")]
    public string UserId { get; set; } = string.Empty;

    [BsonElement("username")]
    public string Username { get; set; } = string.Empty;

    [BsonElement("userEmail")]
    public string UserEmail { get; set; } = string.Empty;

    [BsonElement("itemKey")]
    public string ItemKey { get; set; } = string.Empty;

    [BsonElement("itemName")]
    public string ItemName { get; set; } = string.Empty;

    [BsonElement("orderCode")]
    public long OrderCode { get; set; }

    [BsonElement("amount")]
    [BsonRepresentation(BsonType.Decimal128)]
    public decimal Amount { get; set; }

    [BsonElement("paymentGateway")]
    public string PaymentGateway { get; set; } = "PayOS";

    [BsonElement("description")]
    public string Description { get; set; } = string.Empty;

    [BsonElement("checkoutUrl")]
    public string CheckoutUrl { get; set; } = string.Empty;

    [BsonElement("qrCode")]
    public string? QrCode { get; set; }

    [BsonElement("paymentLinkId")]
    public string? PaymentLinkId { get; set; }

    [BsonElement("status")]
    public string Status { get; set; } = PaymentStatus.Pending;

    [BsonElement("transactionRef")]
    public string? TransactionRef { get; set; }

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("paidAt")]
    public DateTime? PaidAt { get; set; }

    [BsonElement("note")]
    public string? Note { get; set; }
}
