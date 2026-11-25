using System.ComponentModel.DataAnnotations;

namespace TheEmptyRoom.CoreAPI.DTOs.Requests;

public class UpdateProfileRequest
{
    [MaxLength(50, ErrorMessage = "DisplayName cannot exceed 50 characters.")]
    public string? DisplayName { get; set; }

    [MaxLength(500, ErrorMessage = "Bio cannot exceed 500 characters.")]
    public string? Bio { get; set; }
}
