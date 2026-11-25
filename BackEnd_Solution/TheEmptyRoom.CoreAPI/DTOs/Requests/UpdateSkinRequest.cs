namespace TheEmptyRoom.CoreAPI.DTOs.Requests;

public class UpdateSkinRequest
{
    public string? Name { get; set; }
    public string? Category { get; set; }
    public string? Rarity { get; set; }
    public decimal? Price { get; set; }
    public string? Description { get; set; }
    public string? Lore { get; set; }
    public string? ImageUrl { get; set; }
    public string? ImagePlaceholderText { get; set; }
    public List<string>? Features { get; set; }
    public string? Status { get; set; }
}
