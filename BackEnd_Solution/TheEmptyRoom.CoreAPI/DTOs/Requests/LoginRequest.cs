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
}
