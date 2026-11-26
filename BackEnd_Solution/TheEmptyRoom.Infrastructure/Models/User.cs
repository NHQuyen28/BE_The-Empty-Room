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
    public string? Bio { get; set; }

    [BsonElement("role")]
    public string Role { get; set; } = "user"; // "user" | "admin"

    [BsonElement("status")]
    public string Status { get; set; } = "PENDING"; // "ACTIVE" | "BANNED" | "PENDING"

    [BsonElement("isEmailVerified")]
    public bool IsEmailVerified { get; set; } = false;

    [BsonElement("ownedItemKeys")]
    public List<string> OwnedItemKeys { get; set; } = new();

    [BsonElement("totalSpent")]
    [BsonRepresentation(BsonType.Decimal128)]
    public decimal TotalSpent { get; set; } = 0;

    [BsonElement("orderCount")]
    public int OrderCount { get; set; } = 0;

    [BsonElement("banInfo")]
    public UserBanInfo? BanInfo { get; set; }

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("lastLogin")]
    public DateTime? LastLogin { get; set; }

    // OTP & Password Reset
    [BsonElement("verificationOTP")]
    public string? VerificationOTP { get; set; }

    [BsonElement("verificationOTPExpiryTime")]
    public DateTime? VerificationOTPExpiryTime { get; set; }

    [BsonElement("resetPasswordOTP")]
    public string? ResetPasswordOTP { get; set; }

    [BsonElement("otpExpiryTime")]
    public DateTime? OTPExpiryTime { get; set; }

    [BsonElement("resetToken")]
    public string? ResetToken { get; set; }

    [BsonElement("resetTokenExpiry")]
    public DateTime? ResetTokenExpiry { get; set; }

    [BsonElement("lastResetPasswordOTPSentAt")]
    public DateTime? LastResetPasswordOTPSentAt { get; set; }

    [BsonElement("lastVerificationOTPSentAt")]
    public DateTime? LastVerificationOTPSentAt { get; set; }

    [BsonElement("verificationAttempts")]
    public int VerificationAttempts { get; set; } = 0;

    [BsonElement("resetPasswordAttempts")]
    public int ResetPasswordAttempts { get; set; } = 0;
}
