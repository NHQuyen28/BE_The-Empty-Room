namespace TheEmptyRoom.CoreAPI.DTOs.Responses;

public class AdminAuditLogResponse
{
    public string Id { get; set; } = string.Empty;
    public string AdminId { get; set; } = string.Empty;
    public string? AdminUsername { get; set; }
    public string Action { get; set; } = string.Empty;
    public string TargetUserId { get; set; } = string.Empty;
    public string? TargetUsername { get; set; }
    public string? Reason { get; set; }
    public string? Duration { get; set; }
    public DateTime? BannedUntil { get; set; }
    public string? Details { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class PaymentReconciliationResponse
{
    public string Id { get; set; } = string.Empty;
    public long OrderCode { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string ItemKey { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string RawStatus { get; set; } = string.Empty;
    public string WebhookPayloadSummary { get; set; } = string.Empty;
    public bool NeedsManualReview { get; set; }
    public string? ResolutionType { get; set; }
    public string? ResolutionNote { get; set; }
    public string? ResolvedByAdminId { get; set; }
    public string? ResolvedByAdminUsername { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class AdminReconciliationsListResponse
{
    public List<PaymentReconciliationResponse> Items { get; set; } = new();
    public int Page { get; set; }
    public int Limit { get; set; }
    public long TotalItems { get; set; }
    public int TotalPages { get; set; }
    public long PendingReviewCount { get; set; }
}

