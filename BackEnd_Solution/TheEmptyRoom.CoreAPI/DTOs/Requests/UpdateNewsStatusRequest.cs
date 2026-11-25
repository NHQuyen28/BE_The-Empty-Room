using System.ComponentModel.DataAnnotations;

namespace TheEmptyRoom.CoreAPI.DTOs.Requests;

public class UpdateNewsStatusRequest
{
    [Required(ErrorMessage = "Trạng thái bài viết không được để trống.")]
    public string Status { get; set; } = "published"; // draft, published
}
