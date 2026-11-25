namespace TheEmptyRoom.CoreAPI.DTOs.Responses;

public class AuthResponse
{
    public string Id { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string? DisplayName { get; set; }
    public string Email { get; set; } = string.Empty;
    public string Role { get; set; } = "user";
    public string Status { get; set; } = "ACTIVE";
    public string Token { get; set; } = string.Empty;
    public UserResponse? User { get; set; }
    public DateTime CreatedAt { get; set; }
}
