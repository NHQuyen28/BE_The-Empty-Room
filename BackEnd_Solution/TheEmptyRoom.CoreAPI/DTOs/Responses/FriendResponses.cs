namespace TheEmptyRoom.CoreAPI.DTOs.Responses;

public class FriendSearchItemResponse
{
    public string UserId { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string? DisplayName { get; set; }
    public string RelationStatus { get; set; } = "NONE";
    public string? FriendshipId { get; set; }
}

public class FriendItemResponse
{
    public string FriendshipId { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string? DisplayName { get; set; }
    public DateTime FriendsSince { get; set; }
}

public class FriendRequestItemResponse
{
    public string FriendshipId { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string? DisplayName { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class FriendRequestsResponse
{
    public List<FriendRequestItemResponse> Incoming { get; set; } = new();
    public List<FriendRequestItemResponse> Outgoing { get; set; } = new();
    public int IncomingCount { get; set; }
}

public class SendFriendRequestResponse
{
    public string FriendshipId { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public bool AutoAccepted { get; set; }
    public string FriendUserId { get; set; } = string.Empty;
    public string FriendUsername { get; set; } = string.Empty;
}

