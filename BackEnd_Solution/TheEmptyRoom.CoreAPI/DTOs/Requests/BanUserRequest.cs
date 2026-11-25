using System.ComponentModel.DataAnnotations;

namespace TheEmptyRoom.CoreAPI.DTOs.Requests;

public class BanUserRequest
{
    [Required(ErrorMessage = "Lý do khóa tài khoản là bắt buộc.")]
    public string Reason { get; set; } = string.Empty;

    [Required(ErrorMessage = "Thời hạn khóa tài khoản là bắt buộc.")]
    [RegularExpression("^(1d|3d|7d|30d|permanent)$", ErrorMessage = "Thời hạn không hợp lệ. Chọn: 1d, 3d, 7d, 30d, permanent.")]
    public string Duration { get; set; } = "7d";

    public string? Note { get; set; }
}
