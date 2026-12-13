using System.ComponentModel.DataAnnotations;

namespace TheEmptyRoom.CoreAPI.DTOs.Requests;

public class RedeemTicketRequest
{
    [Required(ErrorMessage = "Mã quà tặng (code) là bắt buộc.")]
    [StringLength(32, MinimumLength = 4, ErrorMessage = "Định dạng mã quà tặng không hợp lệ.")]
    public string Code { get; set; } = string.Empty;

    [StringLength(64, ErrorMessage = "Mã trang phục (itemKey) không hợp lệ.")]
    public string? ItemKey { get; set; }
}

public class GenerateTicketsRequest
{
    [Range(1, 500, ErrorMessage = "Số lượng mã tạo mỗi lần phải từ 1 đến 500.")]
    public int Quantity { get; set; } = 1;

    [StringLength(64, ErrorMessage = "targetItemKey tối đa 64 ký tự.")]
    public string? TargetItemKey { get; set; }

    [StringLength(200, ErrorMessage = "Ghi chú (note) tối đa 200 ký tự.")]
    public string? Note { get; set; }
}

