using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace TheEmptyRoom.Infrastructure.Models;

public static class RewardTicketStatus
{
    public const string Available = "AVAILABLE";
    public const string Claimed = "CLAIMED";
    public const string Redeemed = "REDEEMED";
    public const string Revoked = "REVOKED";

    public static readonly string[] RedeemableStatuses = { Available, Claimed };
    public static readonly string[] RevocableStatuses = { Available, Claimed };
}

[BsonIgnoreExtraElements]
public class RewardTicket
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonElement("code")]
    public string Code { get; set; } = string.Empty;

    [BsonElement("status")]
    public string Status { get; set; } = RewardTicketStatus.Available;

    [BsonElement("batchId")]
    [BsonIgnoreIfNull]
    public string? BatchId { get; set; }

    [BsonElement("note")]
    [BsonIgnoreIfNull]
    public string? Note { get; set; }

    [BsonElement("createdByAdminId")]
    public string CreatedByAdminId { get; set; } = string.Empty;

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("claimedByUserId")]
    [BsonIgnoreIfNull]
    public string? ClaimedByUserId { get; set; }

    [BsonElement("claimedByUsername")]
    [BsonIgnoreIfNull]
    public string? ClaimedByUsername { get; set; }

    [BsonElement("claimedAt")]
    [BsonIgnoreIfNull]
    public DateTime? ClaimedAt { get; set; }

    [BsonElement("redeemedByUserId")]
    [BsonIgnoreIfNull]
    public string? RedeemedByUserId { get; set; }

    [BsonElement("redeemedByUsername")]
    [BsonIgnoreIfNull]
    public string? RedeemedByUsername { get; set; }

    [BsonElement("redeemedAt")]
    [BsonIgnoreIfNull]
    public DateTime? RedeemedAt { get; set; }

    [BsonElement("redeemedItemKey")]
    [BsonIgnoreIfNull]
    public string? RedeemedItemKey { get; set; }

    [BsonElement("revokedByAdminId")]
    [BsonIgnoreIfNull]
    public string? RevokedByAdminId { get; set; }

    [BsonElement("revokedAt")]
    [BsonIgnoreIfNull]
    public DateTime? RevokedAt { get; set; }

    [BsonElement("revokeReason")]
    [BsonIgnoreIfNull]
    public string? RevokeReason { get; set; }

    [BsonElement("lastGiftedByUserId")]
    [BsonIgnoreIfNull]
    public string? LastGiftedByUserId { get; set; }

    [BsonElement("lastGiftedByUsername")]
    [BsonIgnoreIfNull]
    public string? LastGiftedByUsername { get; set; }

    [BsonElement("lastGiftedAt")]
    [BsonIgnoreIfNull]
    public DateTime? LastGiftedAt { get; set; }

    [BsonElement("transferCount")]
    public int TransferCount { get; set; }
}

public sealed class RewardTicketStatusSummary
{
    public long Available { get; set; }
    public long Claimed { get; set; }
    public long Redeemed { get; set; }
    public long Revoked { get; set; }
    public long Total => Available + Claimed + Redeemed + Revoked;
}

public sealed class RewardTicketClaimResult
{
    public string Status { get; init; } = string.Empty; // "CLAIMED" | "HAS_UNUSED_KEY" | "OUT_OF_STOCK"
    public string? Code { get; init; }
}

public sealed class RewardTicketMyKeyResult
{
    public bool HasKey { get; init; }
    public string Status { get; init; } = "NO_KEY"; // "HAS_UNUSED_KEY" | "NO_KEY"
    public string? Code { get; init; }
    public DateTime? ClaimedAt { get; init; }
    public string? GiftedByUsername { get; init; }
    public DateTime? GiftedAt { get; init; }
}

public sealed class RewardTicketRedeemResult
{
    public string Code { get; init; } = string.Empty;
    public string ItemKey { get; init; } = string.Empty;
    public DateTime RedeemedAt { get; init; }
    public List<string> OwnedItemKeys { get; init; } = new();
}

public sealed class RewardTicketGenerateResult
{
    public int Quantity { get; init; }
    public string BatchId { get; init; } = string.Empty;
    public string? Note { get; init; }
    public List<string> Codes { get; init; } = new();
}

public sealed class RewardTicketAdminPageResult
{
    public List<RewardTicket> Items { get; init; } = new();
    public long TotalItems { get; init; }
    public int Page { get; init; }
    public int Limit { get; init; }
    public RewardTicketStatusSummary Summary { get; init; } = new();
}

public sealed class RewardTicketBulkRevokeResult
{
    public int RequestedCount { get; init; }
    public long RevokedCount { get; init; }
    public long SkippedCount { get; init; }
    public long SkippedRedeemedCount { get; init; }
    public long SkippedAlreadyRevokedCount { get; init; }
    public long NotFoundCount { get; init; }
}

public sealed class RewardTicketBatchRevokeResult
{
    public string BatchId { get; init; } = string.Empty;
    public long TotalInBatch { get; init; }
    public long RevokedCount { get; init; }
    public long SkippedRedeemedCount { get; init; }
    public long SkippedAlreadyRevokedCount { get; init; }
}

