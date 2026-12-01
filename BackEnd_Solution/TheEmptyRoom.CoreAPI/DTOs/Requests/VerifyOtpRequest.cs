using System.ComponentModel.DataAnnotations;

namespace TheEmptyRoom.CoreAPI.DTOs.Requests;

public class VerifyOtpRequest
{
    [Required]
    [EmailAddress]
    public string Email { get; set; } = string.Empty;

    [Required]
    public string OTPCode { get; set; } = string.Empty;

    /// <summary>
    /// Purpose of verification: "register" (default) or "reset_password"
    /// </summary>
    public string? Purpose { get; set; } = "register";

    /// <summary>
    /// Login platform when activating account: "web" (default) or "game".
    /// </summary>
    public string? Platform { get; set; } = "web";
}
