using System.ComponentModel.DataAnnotations;

namespace TheEmptyRoom.CoreAPI.DTOs.Requests;

public class CreateSkinRequest
{
    [Required(ErrorMessage = "itemKey là bắt buộc.")]
    [RegularExpression(@"^SKIN_[A-Z0-9_]+$", ErrorMessage = "itemKey phải bắt đầu bằng 'SKIN_' và viết hoa (VD: SKIN_PRIME_GOLD).")]
    public string ItemKey { get; set; } = string.Empty;

    [Required(ErrorMessage = "Tên Skin là bắt buộc.")]
    public string Name { get; set; } = string.Empty;

    public string Category { get; set; } = "outfit";

    [RegularExpression("^(standard|rare|epic|legendary|anomalous)$", ErrorMessage = "Độ hiếm không hợp lệ (standard, rare, epic, legendary, anomalous).")]
    public string Rarity { get; set; } = "standard";

    [Range(0, 100000000, ErrorMessage = "Giá skin không hợp lệ.")]
    public decimal Price { get; set; }

    [Required(ErrorMessage = "Mô tả skin là bắt buộc.")]
    public string Description { get; set; } = string.Empty;

    public string? Lore { get; set; }
    public string? ImageUrl { get; set; }
    public string? ImagePlaceholderText { get; set; }
    public List<string>? Features { get; set; }
    public string Status { get; set; } = "active";
}
