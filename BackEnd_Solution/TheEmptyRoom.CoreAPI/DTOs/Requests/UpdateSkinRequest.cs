namespace TheEmptyRoom.CoreAPI.DTOs.Requests;

public class UpdateSkinRequest
{
    public string? Name { get; set; }
    public string? Category { get; set; }
    public decimal? Price { get; set; }
    public string? Description { get; set; }
    public string? ImageUrl { get; set; }
    public List<string>? ImageUrls { get; set; }
    public string? ImagePlaceholderText { get; set; }
    public string? Status { get; set; }
}
