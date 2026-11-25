namespace TheEmptyRoom.CoreAPI.DTOs.Responses;

public class SkinResponse
{
    public string Id { get; set; } = string.Empty;
    public string ItemKey { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = "outfit";
    public string Rarity { get; set; } = "standard";
    public decimal Price { get; set; }
    public string Description { get; set; } = string.Empty;
    public string Lore { get; set; } = string.Empty;
    public List<string> Features { get; set; } = new();
    public bool Owned { get; set; } = false;
    public string ImagePlaceholderText { get; set; } = string.Empty;
    public string? ImageUrl { get; set; }
    public string Status { get; set; } = "active";
}
