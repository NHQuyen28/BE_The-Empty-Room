using System.ComponentModel.DataAnnotations;

namespace TheEmptyRoom.CoreAPI.DTOs.Requests;

public class ResetPasswordRequest
{
    [Required]
    [EmailAddress]
    public string Email { get; set; } = string.Empty;

    /// <summary>
    /// Reset token issued after successful OTP verification (preferred in v1.3.0)
    /// </summary>
    public string? ResetToken { get; set; }

    /// <summary>
    /// OTP Code fallback for backward compatibility
    /// </summary>
    public string? OTPCode { get; set; }

    [Required]
    [MinLength(6, ErrorMessage = "Password must be at least 6 characters long.")]
    public string NewPassword { get; set; } = string.Empty;
}
