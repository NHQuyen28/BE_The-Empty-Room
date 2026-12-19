using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace TheEmptyRoom.Infrastructure.Models;

public static class FriendshipStatus
{
    public const string Pending = "PENDING";
    public const string Accepted = "ACCEPTED";
}

public static class FriendRelationStatus
{
    public const string None = "NONE";
    public const string PendingSent = "PENDING_SENT";
    public const string PendingReceived = "PENDING_RECEIVED";
    public const string Friend = "FRIEND";
}

[BsonIgnoreExtraElements]
public class Friendship
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonElement("userPairKey")]
    public string UserPairKey { get; set; } = string.Empty;

    [BsonElement("requesterId")]
    public string RequesterId { get; set; } = string.Empty;

    [BsonElement("addresseeId")]
    public string AddresseeId { get; set; } = string.Empty;

    [BsonElement("status")]
    public string Status { get; set; } = FriendshipStatus.Pending;

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("acceptedAt")]
    [BsonIgnoreIfNull]
    public DateTime? AcceptedAt { get; set; }

    [BsonElement("updatedAt")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public static string BuildPairKey(string userId1, string userId2) =>
        string.CompareOrdinal(userId1, userId2) < 0
            ? $"{userId1}_{userId2}"
            : $"{userId2}_{userId1}";
}

public sealed class FriendSearchItem
{
    public string UserId { get; init; } = string.Empty;
    public string Username { get; init; } = string.Empty;
    public string? DisplayName { get; init; }
    public string RelationStatus { get; init; } = FriendRelationStatus.None;
    public string? FriendshipId { get; init; }
}

public sealed class FriendItem
{
    public string FriendshipId { get; init; } = string.Empty;
    public string UserId { get; init; } = string.Empty;
    public string Username { get; init; } = string.Empty;
    public string? DisplayName { get; init; }
    public DateTime FriendsSince { get; init; }
}

public sealed class FriendRequestItem
{
    public string FriendshipId { get; init; } = string.Empty;
    public string UserId { get; init; } = string.Empty;
    public string Username { get; init; } = string.Empty;
    public string? DisplayName { get; init; }
    public DateTime CreatedAt { get; init; }
}

public sealed class FriendRequestsSummary
{
    public List<FriendRequestItem> Incoming { get; init; } = new();
    public List<FriendRequestItem> Outgoing { get; init; } = new();
    public int IncomingCount => Incoming.Count;
}

public sealed class SendFriendRequestResult
{
    public string FriendshipId { get; init; } = string.Empty;
    public string Status { get; init; } = FriendshipStatus.Pending;
    public bool AutoAccepted { get; init; }
    public string FriendUserId { get; init; } = string.Empty;
    public string FriendUsername { get; init; } = string.Empty;
}

