using System.ComponentModel.DataAnnotations;

namespace TheEmptyRoom.CoreAPI.DTOs.Requests;

public class LoginRequest
{
    [Required(ErrorMessage = "Username or email is required.")]
    public string UsernameOrEmail { get; set; } = string.Empty;

    [Required(ErrorMessage = "Password is required.")]
    public string Password { get; set; } = string.Empty;

    /// <summary>
    /// Login platform: "web" (default) or "game".
    /// </summary>
    public string? Platform { get; set; } = "web";

    /// <summary>
    /// Optional client device identifier (e.g. Unity SystemInfo.deviceUniqueIdentifier).
    /// Enables instant same-device crash reconnect on "game" without waiting for OnlineTtl.
    /// </summary>
    [StringLength(128, ErrorMessage = "DeviceId must not exceed 128 characters.")]
    public string? DeviceId { get; set; }
}
