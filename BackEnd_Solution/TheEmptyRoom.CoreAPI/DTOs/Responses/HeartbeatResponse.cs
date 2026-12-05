namespace TheEmptyRoom.CoreAPI.DTOs.Responses;

public class HeartbeatResponse
{
    public PendingGameActionDto? PendingGameAction { get; set; }
}

public class PendingGameActionDto
{
    public string Type { get; set; } = string.Empty;
    public long OrderCode { get; set; }
    public string ItemKey { get; set; } = string.Empty;
    public DateTime RequestedAt { get; set; }
    public List<string> OwnedItemKeys { get; set; } = new();
}
