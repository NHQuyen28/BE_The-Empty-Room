using System.ComponentModel.DataAnnotations;

namespace TheEmptyRoom.CoreAPI.DTOs.Requests;

public class RedeemTicketRequest
{
    [Required(ErrorMessage = "Mã quà tặng (code) là bắt buộc.")]
    [StringLength(32, MinimumLength = 4, ErrorMessage = "Định dạng mã quà tặng không hợp lệ.")]
    public string Code { get; set; } = string.Empty;

    [Required(ErrorMessage = "Mã trang phục (itemKey) là bắt buộc.")]
    [StringLength(64, MinimumLength = 1, ErrorMessage = "Mã trang phục (itemKey) không hợp lệ.")]
    public string ItemKey { get; set; } = string.Empty;
}

public class GenerateTicketsRequest
{
    [Range(1, 500, ErrorMessage = "Số lượng mã tạo mỗi lần phải từ 1 đến 500.")]
    public int Quantity { get; set; } = 1;

    [StringLength(200, ErrorMessage = "Ghi chú (note) tối đa 200 ký tự.")]
    public string? Note { get; set; }
}

public class BulkRevokeTicketsRequest
{
    public List<string> TicketIds { get; set; } = new();

    [StringLength(200, ErrorMessage = "Lý do thu hồi (reason) tối đa 200 ký tự.")]
    public string? Reason { get; set; }
}

public class RevokeBatchTicketsRequest
{
    [StringLength(100, ErrorMessage = "Mã lô (batchId) tối đa 100 ký tự.")]
    public string BatchId { get; set; } = string.Empty;

    [StringLength(200, ErrorMessage = "Lý do thu hồi (reason) tối đa 200 ký tự.")]
    public string? Reason { get; set; }
}

public class SendTicketToFriendRequest
{
    [StringLength(64)]
    public string? TicketId { get; set; }

    [StringLength(32)]
    public string? Code { get; set; }

    [Required(ErrorMessage = "friendUserId là bắt buộc.")]
    [StringLength(64)]
    public string FriendUserId { get; set; } = string.Empty;

    [StringLength(120, ErrorMessage = "Lời nhắn tối đa 120 ký tự.")]
    public string? Message { get; set; }
}

