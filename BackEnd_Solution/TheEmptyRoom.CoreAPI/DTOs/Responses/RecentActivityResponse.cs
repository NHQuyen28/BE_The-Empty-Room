namespace TheEmptyRoom.CoreAPI.DTOs.Responses;

public class RecentActivityResponse
{
    public string Id { get; set; } = string.Empty;
    public string Type { get; set; } = "system"; // order, user, system
    public string Actor { get; set; } = string.Empty;
    public string? ActorEmail { get; set; }
    public string Action { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    public decimal? Amount { get; set; }
    public string? PaymentStatus { get; set; }
    public string StatusText { get; set; } = string.Empty;
    public string StatusType { get; set; } = "info"; // success, pending, danger, info, warning
    public DateTime Timestamp { get; set; }
    public string? TargetRoute { get; set; }
    public string? TargetLabel { get; set; }
}
