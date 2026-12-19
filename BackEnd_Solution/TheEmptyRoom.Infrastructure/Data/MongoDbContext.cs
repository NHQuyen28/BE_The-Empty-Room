using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Data;

public class MongoDbContext
{
    /// <summary>
    /// Shared case-insensitive Collation (en, Strength=Secondary) used by both Unique Indexes
    /// and FindOptions queries on Username/Email so MongoDB executes IXSCAN instead of COLLSCAN.
    /// </summary>
    public static readonly Collation CaseInsensitiveCollation = new("en", strength: CollationStrength.Secondary);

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

    public IMongoCollection<AdminAuditLog> AdminAuditLogs =>
        _database.GetCollection<AdminAuditLog>(_settings.AdminAuditLogsCollectionName);

    public IMongoCollection<PaymentReconciliation> PaymentReconciliations =>
        _database.GetCollection<PaymentReconciliation>(_settings.PaymentReconciliationsCollectionName);

    public IMongoCollection<RewardTicket> RewardTickets =>
        _database.GetCollection<RewardTicket>(_settings.RewardTicketsCollectionName);

    public IMongoCollection<Friendship> Friendships =>
        _database.GetCollection<Friendship>(_settings.FriendshipsCollectionName);

    public IMongoCollection<TicketTransfer> TicketTransfers =>
        _database.GetCollection<TicketTransfer>(_settings.TicketTransfersCollectionName);

    public IMongoClient Client => _client;

    public IMongoDatabase Database => _database;

    private void InitializeIndexes()
    {
        try
        {
            var usernameIndexKeys = Builders<User>.IndexKeys.Ascending(u => u.Username);
            var usernameIndexOptions = new CreateIndexOptions
            {
                Unique = true,
                Name = "ux_users_username",
                Collation = CaseInsensitiveCollation
            };

            var emailIndexKeys = Builders<User>.IndexKeys.Ascending(u => u.Email);
            var emailIndexOptions = new CreateIndexOptions
            {
                Unique = true,
                Name = "ux_users_email",
                Collation = CaseInsensitiveCollation
            };

            EnsureCollationIndex(Users, "ux_users_username", usernameIndexKeys, usernameIndexOptions);
            EnsureCollationIndex(Users, "ux_users_email", emailIndexKeys, emailIndexOptions);

            var statusIndexKeys = Builders<User>.IndexKeys.Ascending(u => u.Status);
            var statusIndexModel = new CreateIndexModel<User>(statusIndexKeys, new CreateIndexOptions { Name = "ix_users_status" });

            var createdAtIdIndexKeys = Builders<User>.IndexKeys
                .Descending(u => u.CreatedAt)
                .Descending(u => u.Id);
            var createdAtIdIndexModel = new CreateIndexModel<User>(
                createdAtIdIndexKeys,
                new CreateIndexOptions { Name = "ix_users_created_at_id" });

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

            Users.Indexes.CreateMany(new[] { statusIndexModel, createdAtIdIndexModel, pendingUsersTtlModel });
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
            var paymentCreatedAtIdIndex = Builders<Models.Payment>.IndexKeys
                .Descending(p => p.CreatedAt)
                .Descending(p => p.Id);
            var paymentUserIdCreatedAtIndex = Builders<Models.Payment>.IndexKeys
                .Ascending(p => p.UserId)
                .Descending(p => p.CreatedAt)
                .Descending(p => p.Id);
            var paymentActivePendingUserItemIndex = Builders<Models.Payment>.IndexKeys
                .Ascending(p => p.UserId)
                .Ascending(p => p.ItemKey);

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
                    new CreateIndexOptions { Name = "ix_payments_status_expiry_time" }),
                new CreateIndexModel<Models.Payment>(
                    paymentCreatedAtIdIndex,
                    new CreateIndexOptions { Name = "ix_payments_created_at_id" }),
                new CreateIndexModel<Models.Payment>(
                    paymentUserIdCreatedAtIndex,
                    new CreateIndexOptions { Name = "ix_payments_userid_created_at" }),
                new CreateIndexModel<Models.Payment>(
                    paymentActivePendingUserItemIndex,
                    new CreateIndexOptions<Models.Payment>
                    {
                        Unique = true,
                        Name = "ux_payments_active_pending_user_item",
                        PartialFilterExpression = Builders<Models.Payment>.Filter.Eq(p => p.Status, PaymentStatus.Pending)
                    })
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
            var skinActiveSortIndex = Builders<Skin>.IndexKeys
                .Ascending(s => s.Status)
                .Ascending(s => s.SortOrder)
                .Descending(s => s.CreatedAt)
                .Descending(s => s.Id);
            var skinAdminCreatedAtIndex = Builders<Skin>.IndexKeys
                .Descending(s => s.CreatedAt)
                .Descending(s => s.Id);
            var skinStatusCreatedAtIndex = Builders<Skin>.IndexKeys
                .Ascending(s => s.Status)
                .Descending(s => s.CreatedAt)
                .Descending(s => s.Id);

            Skins.Indexes.CreateMany(new[]
            {
                new CreateIndexModel<Skin>(
                    skinItemKeyIndex,
                    new CreateIndexOptions { Unique = true, Name = "ux_skins_item_key" }),
                new CreateIndexModel<Skin>(
                    skinActiveSortIndex,
                    new CreateIndexOptions { Name = "ix_skins_status_sortorder_createdat_id" }),
                new CreateIndexModel<Skin>(
                    skinAdminCreatedAtIndex,
                    new CreateIndexOptions { Name = "ix_skins_createdat_id" }),
                new CreateIndexModel<Skin>(
                    skinStatusCreatedAtIndex,
                    new CreateIndexOptions { Name = "ix_skins_status_createdat_id" })
            });

            // Backfill legacy Skin documents missing OCC version or sortOrder
            Skins.UpdateMany(
                Builders<Skin>.Filter.Or(
                    Builders<Skin>.Filter.Exists("version", false),
                    Builders<Skin>.Filter.Eq("version", MongoDB.Bson.BsonNull.Value)),
                Builders<Skin>.Update.Set("version", 1L));

            Skins.UpdateMany(
                Builders<Skin>.Filter.Or(
                    Builders<Skin>.Filter.Exists("sortOrder", false),
                    Builders<Skin>.Filter.Eq("sortOrder", MongoDB.Bson.BsonNull.Value)),
                Builders<Skin>.Update.Set("sortOrder", 0));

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

        try
        {
            var auditCreatedAtKeys = Builders<AdminAuditLog>.IndexKeys
                .Descending(l => l.CreatedAt)
                .Descending(l => l.Id);
            var auditTargetUserKeys = Builders<AdminAuditLog>.IndexKeys
                .Ascending(l => l.TargetUserId)
                .Descending(l => l.CreatedAt);

            AdminAuditLogs.Indexes.CreateMany(new[]
            {
                new CreateIndexModel<AdminAuditLog>(
                    auditCreatedAtKeys,
                    new CreateIndexOptions { Name = "ix_admin_audit_logs_created_at" }),
                new CreateIndexModel<AdminAuditLog>(
                    auditTargetUserKeys,
                    new CreateIndexOptions { Name = "ix_admin_audit_logs_target_user_created_at" })
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "AdminAuditLogs index creation skipped or encountered an issue.");
        }

        try
        {
            var reconOrderCodeKeys = Builders<PaymentReconciliation>.IndexKeys.Ascending(r => r.OrderCode);
            var reconReviewCreatedKeys = Builders<PaymentReconciliation>.IndexKeys
                .Ascending(r => r.NeedsManualReview)
                .Descending(r => r.CreatedAt);

            PaymentReconciliations.Indexes.CreateMany(new[]
            {
                new CreateIndexModel<PaymentReconciliation>(
                    reconOrderCodeKeys,
                    new CreateIndexOptions { Name = "ix_payment_reconciliations_order_code" }),
                new CreateIndexModel<PaymentReconciliation>(
                    reconReviewCreatedKeys,
                    new CreateIndexOptions { Name = "ix_payment_reconciliations_review_created_at" })
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "PaymentReconciliations index creation skipped or encountered an issue.");
        }

        try
        {
            var ticketCodeKeys = Builders<RewardTicket>.IndexKeys.Ascending(t => t.Code);
            var ticketActiveClaimedByUserKeys = Builders<RewardTicket>.IndexKeys.Ascending(t => t.ClaimedByUserId);
            var ticketStatusCreatedIdKeys = Builders<RewardTicket>.IndexKeys
                .Ascending(t => t.Status)
                .Ascending(t => t.CreatedAt)
                .Ascending(t => t.Id);
            var ticketCreatedIdKeys = Builders<RewardTicket>.IndexKeys
                .Descending(t => t.CreatedAt)
                .Descending(t => t.Id);
            var ticketBatchStatusKeys = Builders<RewardTicket>.IndexKeys
                .Ascending(t => t.BatchId)
                .Ascending(t => t.Status);

            RewardTickets.Indexes.CreateMany(new[]
            {
                new CreateIndexModel<RewardTicket>(
                    ticketCodeKeys,
                    new CreateIndexOptions { Unique = true, Name = "ux_tickets_code" }),
                new CreateIndexModel<RewardTicket>(
                    ticketActiveClaimedByUserKeys,
                    new CreateIndexOptions<RewardTicket>
                    {
                        Unique = true,
                        Name = "ux_tickets_active_claimed_by_user",
                        PartialFilterExpression = Builders<RewardTicket>.Filter.Eq(t => t.Status, RewardTicketStatus.Claimed)
                    }),
                new CreateIndexModel<RewardTicket>(
                    ticketStatusCreatedIdKeys,
                    new CreateIndexOptions { Name = "ix_tickets_status_created_id" }),
                new CreateIndexModel<RewardTicket>(
                    ticketCreatedIdKeys,
                    new CreateIndexOptions { Name = "ix_tickets_created_id" }),
                new CreateIndexModel<RewardTicket>(
                    ticketBatchStatusKeys,
                    new CreateIndexOptions { Name = "ix_tickets_batch_status" })
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "RewardTickets index creation skipped or encountered an issue.");
        }

        try
        {
            var friendshipPairKeys = Builders<Friendship>.IndexKeys.Ascending(f => f.UserPairKey);
            var friendshipRequesterKeys = Builders<Friendship>.IndexKeys
                .Ascending(f => f.RequesterId)
                .Ascending(f => f.Status)
                .Descending(f => f.CreatedAt);
            var friendshipAddresseeKeys = Builders<Friendship>.IndexKeys
                .Ascending(f => f.AddresseeId)
                .Ascending(f => f.Status)
                .Descending(f => f.CreatedAt);

            Friendships.Indexes.CreateMany(new[]
            {
                new CreateIndexModel<Friendship>(
                    friendshipPairKeys,
                    new CreateIndexOptions { Unique = true, Name = "ux_friendships_pair_key" }),
                new CreateIndexModel<Friendship>(
                    friendshipRequesterKeys,
                    new CreateIndexOptions { Name = "ix_friendships_requester_status_created" }),
                new CreateIndexModel<Friendship>(
                    friendshipAddresseeKeys,
                    new CreateIndexOptions { Name = "ix_friendships_addressee_status_created" })
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Friendships index creation skipped or encountered an issue.");
        }

        try
        {
            var transferFromKeys = Builders<TicketTransfer>.IndexKeys
                .Ascending(t => t.FromUserId)
                .Descending(t => t.TransferredAt);
            var transferToKeys = Builders<TicketTransfer>.IndexKeys
                .Ascending(t => t.ToUserId)
                .Descending(t => t.TransferredAt);

            TicketTransfers.Indexes.CreateMany(new[]
            {
                new CreateIndexModel<TicketTransfer>(
                    transferFromKeys,
                    new CreateIndexOptions { Name = "ix_ticket_transfers_from_at" }),
                new CreateIndexModel<TicketTransfer>(
                    transferToKeys,
                    new CreateIndexOptions { Name = "ix_ticket_transfers_to_at" })
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "TicketTransfers index creation skipped or encountered an issue.");
        }
    }

    private void EnsureCollationIndex<T>(
        IMongoCollection<T> collection,
        string indexName,
        IndexKeysDefinition<T> keys,
        CreateIndexOptions options)
    {
        try
        {
            var existingIndexes = collection.Indexes.List().ToList();
            var existing = existingIndexes.FirstOrDefault(doc =>
                doc.TryGetValue("name", out var nameVal) &&
                string.Equals(nameVal.AsString, indexName, StringComparison.Ordinal));

            if (existing != null)
            {
                var hasExpectedCollation = existing.TryGetValue("collation", out var colVal)
                    && colVal.IsBsonDocument
                    && colVal.AsBsonDocument.TryGetValue("locale", out var locVal)
                    && string.Equals(locVal.AsString, "en", StringComparison.OrdinalIgnoreCase)
                    && colVal.AsBsonDocument.TryGetValue("strength", out var strVal)
                    && strVal.ToInt32() == (int)CollationStrength.Secondary;

                if (!hasExpectedCollation)
                {
                    _logger.LogInformation("Dropping legacy non-collation index '{IndexName}' before recreating with case-insensitive Collation.", indexName);
                    collection.Indexes.DropOne(indexName);
                }
            }

            collection.Indexes.CreateOne(new CreateIndexModel<T>(keys, options));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed ensuring collation index '{IndexName}'. Manual index migration may be required if case-insensitive duplicate values exist.", indexName);
        }
    }
}
