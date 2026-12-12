using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Data;

public class MongoDbContext
{
    static MongoDbContext()
    {
        var conventionPack = new MongoDB.Bson.Serialization.Conventions.ConventionPack
        {
            new MongoDB.Bson.Serialization.Conventions.IgnoreExtraElementsConvention(true)
        };
        MongoDB.Bson.Serialization.Conventions.ConventionRegistry.Register(
            "TER_GlobalIgnoreExtraElements",
            conventionPack,
            _ => true);
    }

    private readonly IMongoClient _client;
    private readonly IMongoDatabase _database;
    private readonly MongoDbSettings _settings;
    private readonly ILogger<MongoDbContext> _logger;

    public MongoDbContext(IOptions<MongoDbSettings> settings, ILogger<MongoDbContext> logger)
    {
        _settings = settings.Value;
        _logger = logger;
        _client = new MongoClient(_settings.ConnectionString);
        _database = _client.GetDatabase(_settings.DatabaseName);
        InitializeIndexes();
    }

    public IMongoCollection<User> Users => 
        _database.GetCollection<User>(_settings.UsersCollectionName);

    public IMongoCollection<Models.Payment> Payments =>
        _database.GetCollection<Models.Payment>(_settings.PaymentsCollectionName);

    public IMongoCollection<Skin> Skins =>
        _database.GetCollection<Skin>(_settings.SkinsCollectionName);

    public IMongoCollection<NewsPost> NewsPosts =>
        _database.GetCollection<NewsPost>(_settings.NewsPostsCollectionName);

    public IMongoCollection<OtpToken> OtpTokens =>
        _database.GetCollection<OtpToken>(_settings.OtpTokensCollectionName);

    public IMongoCollection<SsoCode> SsoCodes =>
        _database.GetCollection<SsoCode>(_settings.SsoCodesCollectionName);

    public IMongoClient Client => _client;

    public IMongoDatabase Database => _database;

    private void InitializeIndexes()
    {
        try
        {
            var usernameIndexKeys = Builders<User>.IndexKeys.Ascending(u => u.Username);
            var usernameIndexOptions = new CreateIndexOptions { Unique = true, Name = "ux_users_username" };
            var usernameIndexModel = new CreateIndexModel<User>(usernameIndexKeys, usernameIndexOptions);

            var emailIndexKeys = Builders<User>.IndexKeys.Ascending(u => u.Email);
            var emailIndexOptions = new CreateIndexOptions { Unique = true, Name = "ux_users_email" };
            var emailIndexModel = new CreateIndexModel<User>(emailIndexKeys, emailIndexOptions);

            var statusIndexKeys = Builders<User>.IndexKeys.Ascending(u => u.Status);
            var statusIndexModel = new CreateIndexModel<User>(statusIndexKeys, new CreateIndexOptions { Name = "ix_users_status" });

            var pendingUsersTtlKeys = Builders<User>.IndexKeys.Ascending(u => u.CreatedAt);
            var pendingUsersTtlOptions = new CreateIndexOptions<User>
            {
                Name = "ttl_users_pending_created_at",
                ExpireAfter = TimeSpan.FromHours(24),
                PartialFilterExpression = Builders<User>.Filter.And(
                    Builders<User>.Filter.Eq(u => u.Status, "PENDING"),
                    Builders<User>.Filter.Eq(u => u.IsEmailVerified, false))
            };
            var pendingUsersTtlModel = new CreateIndexModel<User>(pendingUsersTtlKeys, pendingUsersTtlOptions);

            Users.Indexes.CreateMany(new[] { usernameIndexModel, emailIndexModel, statusIndexModel, pendingUsersTtlModel });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Users index creation skipped or encountered an issue.");
        }

        try
        {
            var paymentOrderCodeIndex = Builders<Models.Payment>.IndexKeys.Ascending(p => p.OrderCode);
            var paymentUserIdIndex = Builders<Models.Payment>.IndexKeys.Ascending(p => p.UserId);
            var paymentStatusIndex = Builders<Models.Payment>.IndexKeys.Ascending(p => p.Status);
            var paymentStatusExpiryIndex = Builders<Models.Payment>.IndexKeys
                .Ascending(p => p.Status)
                .Ascending(p => p.ExpiryTime);

            Payments.Indexes.CreateMany(new[]
            {
                new CreateIndexModel<Models.Payment>(
                    paymentOrderCodeIndex,
                    new CreateIndexOptions { Unique = true, Name = "ux_payments_order_code" }),
                new CreateIndexModel<Models.Payment>(
                    paymentUserIdIndex,
                    new CreateIndexOptions { Name = "ix_payments_user_id" }),
                new CreateIndexModel<Models.Payment>(
                    paymentStatusIndex,
                    new CreateIndexOptions { Name = "ix_payments_status" }),
                new CreateIndexModel<Models.Payment>(
                    paymentStatusExpiryIndex,
                    new CreateIndexOptions { Name = "ix_payments_status_expiry_time" })
            });

            // Backfill expiryTime = createdAt + 5 minutes for legacy Payment documents missing expiryTime
            var missingExpiryFilter = Builders<Models.Payment>.Filter.Or(
                Builders<Models.Payment>.Filter.Exists("expiryTime", false),
                Builders<Models.Payment>.Filter.Eq("expiryTime", MongoDB.Bson.BsonNull.Value));
            var backfillPipeline = PipelineDefinition<Models.Payment, Models.Payment>.Create(new[]
            {
                new MongoDB.Bson.BsonDocument("$set", new MongoDB.Bson.BsonDocument(
                    "expiryTime",
                    new MongoDB.Bson.BsonDocument("$add", new MongoDB.Bson.BsonArray
                    {
                        new MongoDB.Bson.BsonDocument("$ifNull", new MongoDB.Bson.BsonArray
                        {
                            new MongoDB.Bson.BsonDocument("$ifNull", new MongoDB.Bson.BsonArray { "$createdAt", "$CreatedAt" }),
                            "$$NOW"
                        }),
                        (long)Models.Payment.PendingDuration.TotalMilliseconds
                    })))
            });
            Payments.UpdateMany(missingExpiryFilter, backfillPipeline);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Payments index creation skipped or encountered an issue.");
        }

        try
        {
            var skinItemKeyIndex = Builders<Skin>.IndexKeys.Ascending(s => s.ItemKey);
            Skins.Indexes.CreateOne(new CreateIndexModel<Skin>(
                skinItemKeyIndex,
                new CreateIndexOptions { Unique = true, Name = "ux_skins_item_key" }));

            // Dọn các trường cũ không còn dùng trong collection Skins
            Skins.UpdateMany(
                Builders<Skin>.Filter.Or(
                    Builders<Skin>.Filter.Exists("rarity", true),
                    Builders<Skin>.Filter.Exists("features", true)
                ),
                Builders<Skin>.Update
                    .Unset("rarity")
                    .Unset("features")
            );
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Skins index creation skipped or encountered an issue.");
        }

        try
        {
            var newsStatusIndexKeys = Builders<NewsPost>.IndexKeys
                .Ascending(n => n.Status)
                .Descending(n => n.Pinned)
                .Descending(n => n.CreatedAt);
            var newsCategoryIndexKeys = Builders<NewsPost>.IndexKeys.Ascending(n => n.Category);

            NewsPosts.Indexes.CreateMany(new[]
            {
                new CreateIndexModel<NewsPost>(newsStatusIndexKeys, new CreateIndexOptions { Name = "ix_newsposts_status_pinned_createdat" }),
                new CreateIndexModel<NewsPost>(newsCategoryIndexKeys, new CreateIndexOptions { Name = "ix_newsposts_category" })
            });

            // Dọn các trường cũ không còn dùng trong collection NewsPosts
            NewsPosts.UpdateMany(
                Builders<NewsPost>.Filter.Or(
                    Builders<NewsPost>.Filter.Exists("readTime", true),
                    Builders<NewsPost>.Filter.Exists("subtitle", true),
                    Builders<NewsPost>.Filter.Exists("lastEditedBy", true)
                ),
                Builders<NewsPost>.Update
                    .Unset("readTime")
                    .Unset("subtitle")
                    .Unset("lastEditedBy")
            );
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "NewsPosts index creation skipped or encountered an issue.");
        }

        try
        {
            var otpUserPurposeIndexKeys = Builders<OtpToken>.IndexKeys
                .Ascending(t => t.UserId)
                .Ascending(t => t.Purpose);
            var otpTtlIndexKeys = Builders<OtpToken>.IndexKeys.Ascending(t => t.ExpiresAt);

            OtpTokens.Indexes.CreateMany(new[]
            {
                new CreateIndexModel<OtpToken>(
                    otpUserPurposeIndexKeys,
                    new CreateIndexOptions { Unique = true, Name = "ux_otptokens_userid_purpose" }),
                new CreateIndexModel<OtpToken>(
                    otpTtlIndexKeys,
                    new CreateIndexOptions { ExpireAfter = TimeSpan.Zero, Name = "ttl_otptokens_expires_at" })
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "OtpTokens index creation skipped or encountered an issue.");
        }

        try
        {
            var ssoCodeIndexKeys = Builders<SsoCode>.IndexKeys.Ascending(s => s.Code);
            var ssoTtlIndexKeys = Builders<SsoCode>.IndexKeys.Ascending(s => s.ExpiresAt);

            SsoCodes.Indexes.CreateMany(new[]
            {
                new CreateIndexModel<SsoCode>(
                    ssoCodeIndexKeys,
                    new CreateIndexOptions { Unique = true, Name = "ux_ssocodes_code" }),
                new CreateIndexModel<SsoCode>(
                    ssoTtlIndexKeys,
                    new CreateIndexOptions { ExpireAfter = TimeSpan.Zero, Name = "ttl_ssocodes_expires_at" })
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "SsoCodes index creation skipped or encountered an issue.");
        }
    }
}
