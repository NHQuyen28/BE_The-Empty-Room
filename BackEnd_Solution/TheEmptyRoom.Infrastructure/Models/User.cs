using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace TheEmptyRoom.Infrastructure.Models;

[BsonIgnoreExtraElements]
public class UserBanInfo
{
    [BsonElement("reason")]
    public string Reason { get; set; } = string.Empty;

    [BsonElement("duration")]
    public string Duration { get; set; } = "7d"; // 1d, 3d, 7d, 30d, permanent

    [BsonElement("durationText")]
    public string DurationText { get; set; } = "7 Ngày";

    [BsonElement("bannedAt")]
    public DateTime BannedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("bannedUntil")]
    public DateTime? BannedUntil { get; set; }

    [BsonElement("note")]
    public string? Note { get; set; }
}

[BsonIgnoreExtraElements]
public class User
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonElement("username")]
    public string Username { get; set; } = string.Empty;

    [BsonElement("displayName")]
    public string? DisplayName { get; set; }

    [BsonElement("email")]
    public string Email { get; set; } = string.Empty;

    [BsonElement("password")]
    public string Password { get; set; } = string.Empty;

    [BsonElement("bio")]
    [BsonIgnoreIfNull]
    public string? Bio { get; set; }

    [BsonElement("role")]
    public string Role { get; set; } = "user"; // "user" | "admin"

    [BsonElement("status")]
    public string Status { get; set; } = "PENDING"; // "ACTIVE" | "BANNED" | "PENDING"

    [BsonElement("isEmailVerified")]
    public bool IsEmailVerified { get; set; } = false;

    [BsonElement("isWebOnline")]
    public bool IsWebOnline { get; set; } = false;

    [BsonElement("isGameOnline")]
    public bool IsGameOnline { get; set; } = false;

    [BsonElement("gameLastSeenAt")]
    [BsonIgnoreIfNull]
    public DateTime? GameLastSeenAt { get; set; }

    [BsonElement("webLastSeenAt")]
    [BsonIgnoreIfNull]
    public DateTime? WebLastSeenAt { get; set; }

    [BsonElement("activeGameSessionId")]
    [BsonIgnoreIfNull]
    public string? ActiveGameSessionId { get; set; }

    [BsonElement("activeWebSessionId")]
    [BsonIgnoreIfNull]
    public string? ActiveWebSessionId { get; set; }

    [BsonElement("activeGameDeviceId")]
    [BsonIgnoreIfNull]
    public string? ActiveGameDeviceId { get; set; }

    [BsonElement("activeWebDeviceId")]
    [BsonIgnoreIfNull]
    public string? ActiveWebDeviceId { get; set; }

    [BsonElement("ownedItemKeys")]
    public List<string> OwnedItemKeys { get; set; } = new();

    [BsonElement("totalSpent")]
    [BsonRepresentation(BsonType.Decimal128)]
    public decimal TotalSpent { get; set; } = 0;

    [BsonElement("orderCount")]
    public int OrderCount { get; set; } = 0;

    [BsonElement("banInfo")]
    [BsonIgnoreIfNull]
    public UserBanInfo? BanInfo { get; set; }

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("lastLogin")]
    [BsonIgnoreIfNull]
    public DateTime? LastLogin { get; set; }
}
