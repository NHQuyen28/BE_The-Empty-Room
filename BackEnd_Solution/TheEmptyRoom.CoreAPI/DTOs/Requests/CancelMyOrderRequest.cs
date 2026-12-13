using System.ComponentModel.DataAnnotations;

namespace TheEmptyRoom.CoreAPI.DTOs.Requests;

public class CancelMyOrderRequest
{
    [StringLength(200, ErrorMessage = "Lý do hủy không được vượt quá 200 ký tự.")]
    public string? Reason { get; set; }
}

