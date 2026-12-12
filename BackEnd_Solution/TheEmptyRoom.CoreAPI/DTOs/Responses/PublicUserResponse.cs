namespace TheEmptyRoom.CoreAPI.DTOs.Responses;

/// <summary>
/// Minimal public profile returned when a non-admin user requests another player's profile by ID.
/// Prevents IDOR/BOLA exposure of Email, OwnedItemKeys, TotalSpent, OrderCount, BanInfo, Status, and Role.
/// </summary>
public class PublicUserResponse
{
    public string Id { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string? DisplayName { get; set; }
}

