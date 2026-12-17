using System.Text.Json.Serialization;

namespace TheEmptyRoom.CoreAPI.DTOs.Responses;

public class ClaimTicketResponse
{
    public string Status { get; set; } = string.Empty; // "CLAIMED" | "HAS_UNUSED_KEY" | "OUT_OF_STOCK"

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Code { get; set; }
}

public class MyTicketKeyResponse
{
    public bool HasKey { get; set; }
    public string Status { get; set; } = "NO_KEY"; // "HAS_UNUSED_KEY" | "NO_KEY"
    public string? Code { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? ClaimedAt { get; set; }
}

public class RedeemTicketResponse
{
    public string Code { get; set; } = string.Empty;
    public string ItemKey { get; set; } = string.Empty;
    public DateTime RedeemedAt { get; set; }
    public List<string> OwnedItemKeys { get; set; } = new();
}

public class GenerateTicketsResponse
{
    public int Quantity { get; set; }
    public string BatchId { get; set; } = string.Empty;
    public string? Note { get; set; }
    public List<string> Codes { get; set; } = new();
}

public class AdminTicketItemResponse
{
    public string Id { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string? BatchId { get; set; }
    public string? Note { get; set; }
    public string CreatedByAdminId { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public string? ClaimedByUserId { get; set; }
    public string? ClaimedByUsername { get; set; }
    public DateTime? ClaimedAt { get; set; }
    public string? RedeemedByUserId { get; set; }
    public string? RedeemedByUsername { get; set; }
    public DateTime? RedeemedAt { get; set; }
    public string? RedeemedItemKey { get; set; }
    public string? RevokedByAdminId { get; set; }
    public DateTime? RevokedAt { get; set; }
    public string? RevokeReason { get; set; }
}

public class AdminTicketSummaryResponse
{
    public long Available { get; set; }
    public long Claimed { get; set; }
    public long Redeemed { get; set; }
    public long Revoked { get; set; }
    public long Total { get; set; }
}

public class AdminTicketsListResponse
{
    public List<AdminTicketItemResponse> Items { get; set; } = new();
    public int Page { get; set; }
    public int Limit { get; set; }
    public long TotalItems { get; set; }
    public int TotalPages { get; set; }
    public AdminTicketSummaryResponse Summary { get; set; } = new();
}

public class BulkRevokeTicketsResponse
{
    public int RequestedCount { get; set; }
    public long RevokedCount { get; set; }
    public long SkippedCount { get; set; }
    public long SkippedRedeemedCount { get; set; }
    public long SkippedAlreadyRevokedCount { get; set; }
    public long NotFoundCount { get; set; }
}

public class RevokeBatchTicketsResponse
{
    public string BatchId { get; set; } = string.Empty;
    public long TotalInBatch { get; set; }
    public long RevokedCount { get; set; }
    public long SkippedRedeemedCount { get; set; }
    public long SkippedAlreadyRevokedCount { get; set; }
}

