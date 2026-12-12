using System.ComponentModel.DataAnnotations;

namespace TheEmptyRoom.CoreAPI.DTOs.Requests;

public class CreateSkinRequest
{
    [Required(ErrorMessage = "itemKey là bắt buộc.")]
    [RegularExpression(@"^[a-zA-Z0-9_-]{1,24}$", ErrorMessage = "itemKey chỉ được chứa chữ cái, số, dấu gạch dưới (_) hoặc gạch ngang (-), tối đa 24 ký tự (VD: kane, soldier, the_boss).")]
    public string ItemKey { get; set; } = string.Empty;

    [Required(ErrorMessage = "Tên Skin là bắt buộc.")]
    public string Name { get; set; } = string.Empty;

    public string Category { get; set; } = "outfit";

    [Range(typeof(decimal), "2000", "100000000", ErrorMessage = "Giá skin phải từ 2,000 đến 100,000,000 VND.")]
    public decimal Price { get; set; }

    [Required(ErrorMessage = "Mô tả skin là bắt buộc.")]
    public string Description { get; set; } = string.Empty;

    public string? ImageUrl { get; set; }
    public List<string>? ImageUrls { get; set; }
    public string? ImagePlaceholderText { get; set; }

    [RegularExpression("^(active|hidden)$", ErrorMessage = "Status must be 'active' or 'hidden'.")]
    public string Status { get; set; } = "active";

    public int SortOrder { get; set; } = 0;
}
