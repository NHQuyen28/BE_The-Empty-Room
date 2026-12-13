using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace TheEmptyRoom.Infrastructure.Models;

public static class OtpPurpose
{
    public const string EmailVerification = "email_verification";
    public const string ResetPassword = "reset_password";
    public const string PasswordResetToken = "password_reset_token";
    public const string SessionTakeover = "session_takeover";
}

[BsonIgnoreExtraElements]
public class OtpToken
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonRepresentation(BsonType.ObjectId)]
    [BsonElement("userId")]
    public string UserId { get; set; } = string.Empty;

    [BsonElement("purpose")]
    public string Purpose { get; set; } = string.Empty;

    [BsonElement("code")]
    public string Code { get; set; } = string.Empty;

    [BsonElement("attempts")]
    public int Attempts { get; set; } = 0;

    [BsonElement("lastSentAt")]
    public DateTime LastSentAt { get; set; } = DateTime.UtcNow;

    [BsonElement("expiresAt")]
    public DateTime ExpiresAt { get; set; }

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
