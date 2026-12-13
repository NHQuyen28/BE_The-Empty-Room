using System.ComponentModel.DataAnnotations;

namespace TheEmptyRoom.CoreAPI.DTOs.Requests;

public class RequestTakeoverOtpRequest
{
    [Required(ErrorMessage = "Username or email is required.")]
    public string UsernameOrEmail { get; set; } = string.Empty;

    [Required(ErrorMessage = "Password is required.")]
    public string Password { get; set; } = string.Empty;

    /// <summary>
    /// Target platform ("game"). Web-to-Web takeover is intentionally disabled.
    /// </summary>
    public string? Platform { get; set; } = "game";
}

public class ConfirmTakeoverRequest
{
    [Required(ErrorMessage = "Username or email is required.")]
    public string UsernameOrEmail { get; set; } = string.Empty;

    [Required(ErrorMessage = "Password is required.")]
    public string Password { get; set; } = string.Empty;

    [Required(ErrorMessage = "OTP code is required.")]
    [StringLength(12, MinimumLength = 4, ErrorMessage = "Invalid OTP code format.")]
    public string OTPCode { get; set; } = string.Empty;

    /// <summary>
    /// Target platform ("game").
    /// </summary>
    public string? Platform { get; set; } = "game";

    [StringLength(128, ErrorMessage = "DeviceId must not exceed 128 characters.")]
    public string? DeviceId { get; set; }
}

