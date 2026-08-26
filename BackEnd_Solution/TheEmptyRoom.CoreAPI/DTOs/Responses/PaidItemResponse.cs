namespace TheEmptyRoom.CoreAPI.DTOs.Responses;

public class PaidItemResponse
{
    public string Id { get; set; } = string.Empty;
    public string ItemKey { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public string ImageKey { get; set; } = string.Empty;
    public bool Owned { get; set; }
}