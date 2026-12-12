using System.ComponentModel.DataAnnotations;

namespace TheEmptyRoom.CoreAPI.DTOs.Requests;

public class SkinStatusRequest
{
    [RegularExpression("^(active|hidden)$", ErrorMessage = "Status must be 'active' or 'hidden'.")]
    public string? Status { get; set; } // "active" | "hidden"
}
