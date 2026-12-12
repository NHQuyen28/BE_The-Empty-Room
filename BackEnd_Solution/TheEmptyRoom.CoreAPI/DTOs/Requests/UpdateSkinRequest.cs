using System.ComponentModel.DataAnnotations;

namespace TheEmptyRoom.CoreAPI.DTOs.Requests;

public class UpdateSkinRequest
{
    public string? Name { get; set; }
    public string? Category { get; set; }

    [Range(typeof(decimal), "2000", "100000000", ErrorMessage = "Giá skin phải từ 2,000 đến 100,000,000 VND.")]
    public decimal? Price { get; set; }

    public string? Description { get; set; }
    public string? ImageUrl { get; set; }
    public List<string>? ImageUrls { get; set; }
    public string? ImagePlaceholderText { get; set; }

    [RegularExpression("^(active|hidden)$", ErrorMessage = "Status must be 'active' or 'hidden'.")]
    public string? Status { get; set; }

    public int? SortOrder { get; set; }
}
