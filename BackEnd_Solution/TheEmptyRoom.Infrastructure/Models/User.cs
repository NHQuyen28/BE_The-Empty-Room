using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace TheEmptyRoom.Infrastructure.Models;

public class User
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonElement("username")]
    public string Username { get; set; } = string.Empty;

    [BsonElement("email")]
    public string Email { get; set; } = string.Empty;

    [BsonElement("password")]
    public string Password { get; set; } = string.Empty;

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    //OTP
    [BsonElement("resetPasswordOTP")]
    public string? ResetPasswordOTP { get; set; }

    [BsonElement("otpExpiryTime")]
    public DateTime? OTPExpiryTime { get; set; }
    [BsonElement("isEmailVerified")]
    public bool IsEmailVerified { get; set; } = false;

    [BsonElement("verificationOTP")]
    public string? VerificationOTP { get; set; }

    [BsonElement("verificationOTPExpiryTime")]
    public DateTime? VerificationOTPExpiryTime { get; set; }
    [BsonElement("lastResetPasswordOTPSentAt")]
    public DateTime? LastResetPasswordOTPSentAt { get; set; }

    [BsonElement("lastVerificationOTPSentAt")]
    public DateTime? LastVerificationOTPSentAt { get; set; }

    [BsonElement("verificationAttempts")]
    public int VerificationAttempts { get; set; } = 0;

    [BsonElement("resetPasswordAttempts")]
    public int ResetPasswordAttempts { get; set; } = 0;
}
