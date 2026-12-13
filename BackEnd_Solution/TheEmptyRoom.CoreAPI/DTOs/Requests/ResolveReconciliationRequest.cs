using System.ComponentModel.DataAnnotations;

namespace TheEmptyRoom.CoreAPI.DTOs.Requests;

public class ResolveReconciliationRequest
{
    [Required(ErrorMessage = "Loại xử lý (resolutionType) là bắt buộc.")]
    [RegularExpression("^(GRANT_SKIN|REFUNDED)$", ErrorMessage = "resolutionType chỉ chấp nhận 'GRANT_SKIN' hoặc 'REFUNDED'.")]
    public string ResolutionType { get; set; } = string.Empty;

    [Required(ErrorMessage = "Ghi chú xử lý (note) là bắt buộc.")]
    [StringLength(500, MinimumLength = 3, ErrorMessage = "Ghi chú xử lý phải từ 3 đến 500 ký tự.")]
    public string Note { get; set; } = string.Empty;
}

