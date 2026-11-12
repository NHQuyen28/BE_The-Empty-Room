using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace TheEmptyRoom.Infrastructure.Models;

public static class PaymentStatus
{
    public const string Pending = "Pending";
    public const string Paid = "Paid";
    public const string Cancelled = "Cancelled";
}

public class Payment
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonRepresentation(BsonType.ObjectId)]
    public string UserId { get; set; } = string.Empty;
    [BsonRepresentation(BsonType.ObjectId)]
    public string PaidItemId { get; set; } = string.Empty;

    public long OrderCode { get; set; }
    [BsonRepresentation(BsonType.Decimal128)]
    public decimal Amount { get; set; }
    public string Description { get; set; } = string.Empty;
    public string CheckoutUrl { get; set; } = string.Empty;
    public string? PaymentLinkId { get; set; }
    public string Status { get; set; } = PaymentStatus.Pending;
    public string? Reference { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? PaidAt { get; set; }
}