using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace TheEmptyRoom.Infrastructure.Models;

[BsonIgnoreExtraElements]
public class TicketTransfer
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonElement("ticketId")]
    public string TicketId { get; set; } = string.Empty;

    [BsonElement("ticketCode")]
    public string TicketCode { get; set; } = string.Empty;

    [BsonElement("fromUserId")]
    public string FromUserId { get; set; } = string.Empty;

    [BsonElement("fromUsername")]
    public string FromUsername { get; set; } = string.Empty;

    [BsonElement("toUserId")]
    public string ToUserId { get; set; } = string.Empty;

    [BsonElement("toUsername")]
    public string ToUsername { get; set; } = string.Empty;

    [BsonElement("message")]
    [BsonIgnoreIfNull]
    public string? Message { get; set; }

    [BsonElement("transferredAt")]
    public DateTime TransferredAt { get; set; } = DateTime.UtcNow;
}

public sealed class MyTicketItem
{
    public string TicketId { get; init; } = string.Empty;
    public string Code { get; init; } = string.Empty;
    public DateTime? ClaimedAt { get; init; }
    public string? GiftedByUserId { get; init; }
    public string? GiftedByUsername { get; init; }
    public DateTime? GiftedAt { get; init; }
    public int TransferCount { get; init; }
}

public sealed class SendTicketToFriendResult
{
    public string TicketId { get; init; } = string.Empty;
    public string Code { get; init; } = string.Empty;
    public string ToUserId { get; init; } = string.Empty;
    public string ToUsername { get; init; } = string.Empty;
    public string? Message { get; init; }
    public DateTime TransferredAt { get; init; }
}

public sealed class TicketTransferPageResult
{
    public List<TicketTransfer> Items { get; init; } = new();
    public long TotalItems { get; init; }
    public int Page { get; init; }
    public int Limit { get; init; }
}

