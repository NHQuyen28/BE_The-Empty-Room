using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.CoreAPI.DTOs.Responses;

public class UserResponse
{
    public string Id { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string? DisplayName { get; set; }
    public string Email { get; set; } = string.Empty;
    public string? Bio { get; set; }
    public string Role { get; set; } = "user";
    public string Status { get; set; } = "ACTIVE";
    public bool IsWebOnline { get; set; }
    public bool IsGameOnline { get; set; }
    public List<string> OwnedItemKeys { get; set; } = new();
    public decimal TotalSpent { get; set; }
    public int OrderCount { get; set; }
    public UserBanInfo? BanInfo { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? LastLogin { get; set; }
}
