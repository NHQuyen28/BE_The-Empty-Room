namespace TheEmptyRoom.Infrastructure.Data;

public class MongoDbSettings
{
    public const string SectionName = "MongoDbSettings";

    public string ConnectionString { get; set; } = string.Empty;
    public string DatabaseName { get; set; } = string.Empty;
    public string UsersCollectionName { get; set; } = "Users";
    public string PaymentsCollectionName { get; set; } = "Payments";
    public string SkinsCollectionName { get; set; } = "Skins";
    public string NewsPostsCollectionName { get; set; } = "NewsPosts";
    public string OtpTokensCollectionName { get; set; } = "OtpTokens";
    public string SsoCodesCollectionName { get; set; } = "SsoCodes";
    public string AdminAuditLogsCollectionName { get; set; } = "admin_audit_logs";
    public string PaymentReconciliationsCollectionName { get; set; } = "payment_reconciliations";
    public string RewardTicketsCollectionName { get; set; } = "reward_tickets";
    public string FriendshipsCollectionName { get; set; } = "friendships";
    public string TicketTransfersCollectionName { get; set; } = "ticket_transfers";
}
