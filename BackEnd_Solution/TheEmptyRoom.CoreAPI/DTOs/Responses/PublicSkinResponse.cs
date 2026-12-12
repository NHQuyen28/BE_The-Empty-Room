namespace TheEmptyRoom.CoreAPI.DTOs.Responses;

/// <summary>
/// Public storefront skin DTO — intentionally omits internal commercial metrics (SalesCount, Revenue).
/// </summary>
public class PublicSkinResponse
{
    public string Id { get; set; } = string.Empty;
    public string ItemKey { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = "outfit";
    public decimal Price { get; set; }
    public string Description { get; set; } = string.Empty;
    public bool Owned { get; set; } = false;
    public string ImagePlaceholderText { get; set; } = string.Empty;
    public string? ImageUrl { get; set; }
    public List<string> ImageUrls { get; set; } = new();
    public string Status { get; set; } = "active";
    public int SortOrder { get; set; }
    public long Version { get; set; } = 1;
    public DateTime? UpdatedAt { get; set; }
}

