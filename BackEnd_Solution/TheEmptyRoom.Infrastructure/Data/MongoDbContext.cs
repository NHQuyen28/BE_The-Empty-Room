using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Data;

public class MongoDbContext
{
    private readonly IMongoDatabase _database;
    private readonly MongoDbSettings _settings;
    private readonly ILogger<MongoDbContext> _logger;

    public MongoDbContext(IOptions<MongoDbSettings> settings, ILogger<MongoDbContext> logger)
    {
        _settings = settings.Value;
        _logger = logger;
        var client = new MongoClient(_settings.ConnectionString);
        _database = client.GetDatabase(_settings.DatabaseName);
        InitializeIndexes();
    }

    public IMongoCollection<User> Users => 
        _database.GetCollection<User>(_settings.UsersCollectionName);

    public IMongoCollection<Models.Payment> Payments =>
        _database.GetCollection<Models.Payment>(_settings.PaymentsCollectionName);

    public IMongoCollection<PaidItem> PaidItems =>
        _database.GetCollection<PaidItem>(_settings.PaidItemsCollectionName);

    public IMongoCollection<UserPaidItem> UserPaidItems =>
        _database.GetCollection<UserPaidItem>(_settings.UserPaidItemsCollectionName);

    public IMongoDatabase Database => _database;

    private void InitializeIndexes()
    {
        try
        {
            var usersCollection = Users;

            var usernameIndexKeys = Builders<User>.IndexKeys.Ascending(u => u.Username);
            var usernameIndexOptions = new CreateIndexOptions { Unique = true, Name = "ux_users_username" };
            var usernameIndexModel = new CreateIndexModel<User>(usernameIndexKeys, usernameIndexOptions);

            var emailIndexKeys = Builders<User>.IndexKeys.Ascending(u => u.Email);
            var emailIndexOptions = new CreateIndexOptions { Unique = true, Name = "ux_users_email" };
            var emailIndexModel = new CreateIndexModel<User>(emailIndexKeys, emailIndexOptions);

            usersCollection.Indexes.CreateMany(new[] { usernameIndexModel, emailIndexModel });

            var paymentOrderCodeIndex = Builders<Models.Payment>.IndexKeys.Ascending(p => p.OrderCode);
            Payments.Indexes.CreateOne(new CreateIndexModel<Models.Payment>(
                paymentOrderCodeIndex,
                new CreateIndexOptions { Unique = true, Name = "ux_payments_order_code" }));

            var paidItemKeyIndex = Builders<PaidItem>.IndexKeys.Ascending(item => item.ItemKey);
            PaidItems.Indexes.CreateOne(new CreateIndexModel<PaidItem>(
                paidItemKeyIndex,
                new CreateIndexOptions { Unique = true, Name = "ux_paid_items_key" }));

            var ownershipIndex = Builders<UserPaidItem>.IndexKeys
                .Ascending(item => item.UserId)
                .Ascending(item => item.PaidItemId);
            UserPaidItems.Indexes.CreateOne(new CreateIndexModel<UserPaidItem>(
                ownershipIndex,
                new CreateIndexOptions { Unique = true, Name = "ux_user_paid_items_owner_item" }));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Index creation skipped or encountered an issue during MongoDB startup.");
        }
    }
}
