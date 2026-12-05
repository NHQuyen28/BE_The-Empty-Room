namespace TheEmptyRoom.CoreAPI.DTOs.Responses;

public class ReturnToGameResponse
{
    public long OrderCode { get; set; }
    public string ItemKey { get; set; } = string.Empty;
    public string DeepLinkUrl { get; set; } = string.Empty;
    public bool Synced { get; set; } = true;
}
