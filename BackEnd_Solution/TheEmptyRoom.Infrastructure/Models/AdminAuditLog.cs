using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace TheEmptyRoom.Infrastructure.Models;

public static class AdminAuditActions
{
    public const string UpdateUser = "UPDATE_USER";
    public const string BanUser = "BAN_USER";
    public const string UnbanUser = "UNBAN_USER";
    public const string CreateSkin = "CREATE_SKIN";
    public const string UpdateSkin = "UPDATE_SKIN";
    public const string UpdateSkinStatus = "UPDATE_SKIN_STATUS";
    public const string DeleteSkin = "DELETE_SKIN";
    public const string CancelOrder = "CANCEL_ORDER";
    public const string CreateNews = "CREATE_NEWS";
    public const string UpdateNews = "UPDATE_NEWS";
    public const string DeleteNews = "DELETE_NEWS";
    public const string GenerateTickets = "GENERATE_TICKETS";
    public const string RevokeTicket = "REVOKE_TICKET";
    public const string BulkRevokeTickets = "BULK_REVOKE_TICKETS";
    public const string RevokeTicketBatch = "REVOKE_TICKET_BATCH";
    public const string ResolveReconciliation = "RESOLVE_RECONCILIATION";

    public static readonly IReadOnlyList<string> All = new[]
    {
        UpdateUser, BanUser, UnbanUser,
        CreateSkin, UpdateSkin, UpdateSkinStatus, DeleteSkin, CancelOrder,
        CreateNews, UpdateNews, DeleteNews,
        GenerateTickets, RevokeTicket, BulkRevokeTickets, RevokeTicketBatch,
        ResolveReconciliation
    };
}

[BsonIgnoreExtraElements]
public class AdminAuditLog
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonElement("adminId")]
    public string AdminId { get; set; } = string.Empty;

    [BsonElement("adminUsername")]
    [BsonIgnoreIfNull]
    public string? AdminUsername { get; set; }

    [BsonElement("action")]
    public string Action { get; set; } = string.Empty;

    [BsonElement("targetUserId")]
    public string TargetUserId { get; set; } = string.Empty;

    [BsonElement("targetUsername")]
    [BsonIgnoreIfNull]
    public string? TargetUsername { get; set; }

    [BsonElement("reason")]
    [BsonIgnoreIfNull]
    public string? Reason { get; set; }

    [BsonElement("duration")]
    [BsonIgnoreIfNull]
    public string? Duration { get; set; }

    [BsonElement("bannedUntil")]
    [BsonIgnoreIfNull]
    public DateTime? BannedUntil { get; set; }

    [BsonElement("details")]
    [BsonIgnoreIfNull]
    public string? Details { get; set; }

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

