namespace TheEmptyRoom.Infrastructure.Data;

public class MongoDbSettings
{
    public const string SectionName = "MongoDbSettings";

    public string ConnectionString { get; set; } = string.Empty;
    public string DatabaseName { get; set; } = string.Empty;
    public string UsersCollectionName { get; set; } = "Users";
    public string PaymentsCollectionName { get; set; } = "Payments";
    public string PaidItemsCollectionName { get; set; } = "PaidItems";
    public string UserPaidItemsCollectionName { get; set; } = "UserPaidItems";
}
