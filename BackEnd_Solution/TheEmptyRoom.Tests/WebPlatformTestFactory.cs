using System.Collections.Concurrent;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;
using TheEmptyRoom.Infrastructure.Repositories;
using TheEmptyRoom.Infrastructure.Utilities;

namespace TheEmptyRoom.Tests;

/// <summary>
/// Isolated in-memory WebApplicationFactory running the full ASP.NET Core HTTP pipeline
/// (Routing, ModelState, JWT Bearer + jti OnTokenValidated, RBAC, CORS, RateLimiter, Compression, IMemoryCache)
/// without mutating production MongoDB, Cloudinary, Google Apps Script, or PayOS.
/// </summary>
public class WebPlatformTestFactory : WebApplicationFactory<Program>
{
    public InMemoryUserRepository Users { get; } = new();
    public InMemoryOtpTokenRepository OtpTokens { get; } = new();
    public InMemorySsoCodeRepository SsoCodes { get; } = new();
    public InMemoryAdminAuditLogRepository AdminAuditLogs { get; } = new();
    public InMemoryPaymentReconciliationRepository PaymentReconciliations { get; } = new();
    public InMemoryRewardTicketRepository RewardTickets { get; } = new();
    public InMemoryFriendshipRepository Friendships { get; } = new();
    public InMemoryTicketTransferRepository TicketTransfers { get; } = new();
    public InMemoryDatabaseHealthChecker HealthChecker { get; } = new();
    public InMemoryPaymentRepository Payments { get; } = new();
    public InMemorySkinRepository Skins { get; } = new();
    public InMemoryNewsRepository News { get; } = new();
    public InMemoryFileStorageService FileStorage { get; } = new();
    public InMemoryMongoTransactionRunner TransactionRunner { get; }

    public WebPlatformTestFactory()
    {
        TransactionRunner = new InMemoryMongoTransactionRunner(Payments, Users, Skins, RewardTickets);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        // UseSetting applies before Program.cs runs AddInfrastructureServices(builder.Configuration),
        // ensuring tests never depend on local gitignored appsettings.Development.json in CI.
        builder.UseSetting("ASPNETCORE_ENVIRONMENT", "Development");
        builder.UseSetting("JwtSettings:SecretKey", "IntegrationTestSecretKey_MustBeAtLeast32BytesLong12345!");
        builder.UseSetting("JwtSettings:Issuer", "TheEmptyRoomTestIssuer");
        builder.UseSetting("JwtSettings:Audience", "TheEmptyRoomTestAudience");
        builder.UseSetting("JwtSettings:ExpiryInDays", "7");
        builder.UseSetting("PayOS:ClientId", "test-client-id");
        builder.UseSetting("PayOS:ApiKey", "test-api-key");
        builder.UseSetting("PayOS:ChecksumKey", "test-checksum-key-1234567890abcdef");
        builder.UseSetting("PayOS:ReturnUrl", "https://fe-the-empty-room.vercel.app/store?payment=success");
        builder.UseSetting("PayOS:CancelUrl", "https://fe-the-empty-room.vercel.app/store?payment=cancel");
        builder.UseSetting("PayOS:WebhookUrl", "");

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ASPNETCORE_ENVIRONMENT"] = "Development",
                ["JwtSettings:SecretKey"] = "IntegrationTestSecretKey_MustBeAtLeast32BytesLong12345!",
                ["JwtSettings:Issuer"] = "TheEmptyRoomTestIssuer",
                ["JwtSettings:Audience"] = "TheEmptyRoomTestAudience",
                ["JwtSettings:ExpiryInDays"] = "7",
                ["PayOS:ClientId"] = "test-client-id",
                ["PayOS:ApiKey"] = "test-api-key",
                ["PayOS:ChecksumKey"] = "test-checksum-key-1234567890abcdef",
                ["PayOS:ReturnUrl"] = "https://fe-the-empty-room.vercel.app/store?payment=success",
                ["PayOS:CancelUrl"] = "https://fe-the-empty-room.vercel.app/store?payment=cancel",
                ["PayOS:WebhookUrl"] = ""
            });
        });

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IUserRepository>();
            services.RemoveAll<IOtpTokenRepository>();
            services.RemoveAll<ISsoCodeRepository>();
            services.RemoveAll<IAdminAuditLogRepository>();
            services.RemoveAll<IPaymentReconciliationRepository>();
            services.RemoveAll<IRewardTicketRepository>();
            services.RemoveAll<IFriendshipRepository>();
            services.RemoveAll<ITicketTransferRepository>();
            services.RemoveAll<IDatabaseHealthChecker>();
            services.RemoveAll<IPaymentRepository>();
            services.RemoveAll<ISkinRepository>();
            services.RemoveAll<INewsRepository>();
            services.RemoveAll<IFileStorageService>();
            services.RemoveAll<IMongoTransactionRunner>();
            services.RemoveAll<EmailSender>();

            services.AddSingleton<IUserRepository>(Users);
            services.AddSingleton<IOtpTokenRepository>(OtpTokens);
            services.AddSingleton<ISsoCodeRepository>(SsoCodes);
            services.AddSingleton<IAdminAuditLogRepository>(AdminAuditLogs);
            services.AddSingleton<IPaymentReconciliationRepository>(PaymentReconciliations);
            services.AddSingleton<IRewardTicketRepository>(RewardTickets);
            services.AddSingleton<IFriendshipRepository>(Friendships);
            services.AddSingleton<ITicketTransferRepository>(TicketTransfers);
            services.AddSingleton<IDatabaseHealthChecker>(HealthChecker);
            services.AddSingleton<IPaymentRepository>(Payments);
            services.AddSingleton<ISkinRepository>(Skins);
            services.AddSingleton<INewsRepository>(News);
            services.AddSingleton<IFileStorageService>(FileStorage);
            services.AddSingleton<IMongoTransactionRunner>(TransactionRunner);
            services.AddTransient<EmailSender>(sp => new NoOpEmailSender(
                sp.GetRequiredService<IHttpClientFactory>(),
                sp.GetRequiredService<IOptions<EmailSettings>>(),
                sp.GetRequiredService<IConfiguration>(),
                NullLogger<EmailSender>.Instance));
        });
    }

    public User SeedUser(
        string username,
        string email,
        string password,
        string role = "user",
        string status = "ACTIVE",
        bool verified = true,
        List<string>? ownedItems = null,
        UserBanInfo? banInfo = null)
    {
        var user = new User
        {
            Id = ObjectId.GenerateNewId().ToString(),
            Username = username,
            DisplayName = username,
            Email = email.ToLowerInvariant(),
            Password = PasswordHasher.HashPassword(password),
            Role = role,
            Status = status,
            IsEmailVerified = verified,
            OwnedItemKeys = ownedItems ?? new List<string> { DefaultSkins.DefaultCharacterId },
            CreatedAt = DateTime.UtcNow,
            BanInfo = banInfo
        };
        Users.Seed(user);
        return user;
    }

    public Skin SeedSkin(string itemKey, string name, decimal price = 50000, string status = "active")
    {
        var skin = new Skin
        {
            Id = ObjectId.GenerateNewId().ToString(),
            ItemKey = itemKey.ToLowerInvariant(),
            Name = name,
            Category = "outfit",
            Price = price,
            Description = $"Description for {name}",
            ImageUrl = $"/images/{itemKey}.png",
            ImageUrls = new List<string> { $"/images/{itemKey}.png" },
            Status = status,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        Skins.Seed(skin);
        return skin;
    }

    public NewsPost SeedNews(string title, string status = "published", string category = "patch", bool pinned = false)
    {
        var post = new NewsPost
        {
            Id = ObjectId.GenerateNewId().ToString(),
            Title = title,
            Category = category,
            Author = "Admin",
            AuthorRole = "Admin",
            Summary = "Summary",
            BodyText = "## Body",
            Status = status,
            Pinned = pinned,
            ViewsCount = 0,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        News.Seed(post);
        return post;
    }

    public Payment SeedPayment(
        string userId,
        long orderCode,
        string itemKey = "soldier",
        decimal amount = 50000,
        string status = "pending",
        DateTime? createdAt = null,
        DateTime? expiryTime = null)
    {
        var created = createdAt ?? DateTime.UtcNow;
        var payment = new Payment
        {
            Id = ObjectId.GenerateNewId().ToString(),
            UserId = userId,
            Username = "buyer",
            UserEmail = "buyer@ter.com",
            ItemKey = itemKey,
            ItemName = "Soldier",
            OrderCode = orderCode,
            Amount = amount,
            PaymentGateway = "PayOS",
            Status = status,
            CreatedAt = created,
            ExpiryTime = expiryTime ?? created.Add(Payment.PendingDuration)
        };
        Payments.Seed(payment);
        return payment;
    }
}

public class NoOpEmailSender : EmailSender
{
    public NoOpEmailSender(
        IHttpClientFactory httpClientFactory,
        IOptions<EmailSettings> emailSettings,
        IConfiguration config,
        ILogger<EmailSender> logger)
        : base(httpClientFactory, emailSettings, config, logger) { }

    public override Task SendEmailAsync(string toEmail, string subject, string htmlBody) => Task.CompletedTask;
}

public class InMemoryFileStorageService : IFileStorageService
{
    public Task<string> SaveImageAsync(IFormFile file)
    {
        if (file == null || file.Length == 0) throw new ArgumentException("Tệp tin không được để trống.");
        var ext = Path.GetExtension(file.FileName);
        if (string.IsNullOrWhiteSpace(ext) || !new[] { ".png", ".jpg", ".jpeg", ".webp" }.Contains(ext.ToLowerInvariant()))
            throw new ArgumentException("Định dạng tệp không hợp lệ.");
        return Task.FromResult($"https://res.cloudinary.com/demo/image/upload/the-empty-room/upload-posts/{Guid.NewGuid():N}{ext}");
    }

    public Task<string> SaveSkinImageAsync(IFormFile file, string skinId)
    {
        if (file == null || file.Length == 0) throw new ArgumentException("Tệp tin không được để trống.");
        if (string.IsNullOrWhiteSpace(skinId)) throw new ArgumentException("skinId không được để trống.");
        var ext = Path.GetExtension(file.FileName);
        if (string.IsNullOrWhiteSpace(ext) || !new[] { ".png", ".jpg", ".jpeg", ".webp" }.Contains(ext.ToLowerInvariant()))
            throw new ArgumentException("Định dạng tệp không hợp lệ.");
        return Task.FromResult($"https://res.cloudinary.com/demo/image/upload/the-empty-room/skins/{skinId}/{Guid.NewGuid():N}{ext}");
    }
}

public class InMemoryUserRepository : IUserRepository
{
    private readonly ConcurrentDictionary<string, User> _store = new();

    public void Seed(User user)
    {
        user.Id ??= ObjectId.GenerateNewId().ToString();
        _store[user.Id] = user;
    }

    public Task<List<User>> GetAllAsync() =>
        Task.FromResult(_store.Values.OrderByDescending(u => u.CreatedAt).ThenByDescending(u => u.Id, StringComparer.Ordinal).ToList());

    public Task<List<User>> GetAllAsync(int page, int pageSize) =>
        Task.FromResult(_store.Values
            .OrderByDescending(u => u.CreatedAt)
            .ThenByDescending(u => u.Id, StringComparer.Ordinal)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList());

    public Task<User?> GetByIdAsync(string id, IClientSessionHandle? session = null) =>
        Task.FromResult(_store.TryGetValue(id, out var u) ? u : null);

    public Task<User?> GetByUsernameAsync(string username) =>
        Task.FromResult(_store.Values.FirstOrDefault(u => string.Equals(u.Username, username, StringComparison.OrdinalIgnoreCase)));

    public Task<User?> GetByEmailAsync(string email) =>
        Task.FromResult(_store.Values.FirstOrDefault(u => string.Equals(u.Email, email, StringComparison.OrdinalIgnoreCase)));

    public Task<User?> GetByUsernameOrEmailAsync(string identifier) =>
        Task.FromResult(_store.Values.FirstOrDefault(u =>
            string.Equals(u.Username, identifier, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(u.Email, identifier, StringComparison.OrdinalIgnoreCase)));

    public async Task<bool> ExistsByUsernameAsync(string username) => (await GetByUsernameAsync(username)) != null;
    public async Task<bool> ExistsByEmailAsync(string email) => (await GetByEmailAsync(email)) != null;

    public Task<User> CreateAsync(User user)
    {
        user.Id ??= ObjectId.GenerateNewId().ToString();
        user.Username = user.Username.Trim();
        user.Email = user.Email.Trim().ToLowerInvariant();
        _store[user.Id] = user;
        return Task.FromResult(user);
    }

    public Task<bool> TrySetOnlineAsync(string userId, string platform, DateTime lastLogin, string? sessionId = null, TimeSpan? onlineTtl = null, string? deviceId = null)
    {
        if (!_store.TryGetValue(userId, out var u)) return Task.FromResult(false);
        var effectiveTtl = onlineTtl ?? TimeSpan.FromSeconds(90);
        var staleThreshold = lastLogin.Subtract(effectiveTtl);
        var normalizedDeviceId = string.IsNullOrWhiteSpace(deviceId) ? null : deviceId.Trim();
        lock (u)
        {
            if (platform == LoginPlatform.Game)
            {
                var isSameDevice = !string.IsNullOrEmpty(normalizedDeviceId)
                    && string.Equals(u.ActiveGameDeviceId, normalizedDeviceId, StringComparison.Ordinal);

                if (u.IsGameOnline && u.GameLastSeenAt.HasValue && u.GameLastSeenAt.Value >= staleThreshold && !isSameDevice)
                    return Task.FromResult(false);
                u.IsGameOnline = true;
                u.GameLastSeenAt = lastLogin;
                u.ActiveGameSessionId = sessionId;
                u.ActiveGameDeviceId = normalizedDeviceId;
            }
            else
            {
                if (u.IsWebOnline && u.WebLastSeenAt.HasValue && u.WebLastSeenAt.Value >= staleThreshold)
                    return Task.FromResult(false);
                u.IsWebOnline = true;
                u.WebLastSeenAt = lastLogin;
                u.ActiveWebSessionId = sessionId;
                u.ActiveWebDeviceId = normalizedDeviceId;
            }
            u.LastLogin = lastLogin;
            return Task.FromResult(true);
        }
    }

    public Task ForceSetOnlineAsync(string userId, string platform, DateTime lastLogin, string? sessionId = null, string? deviceId = null)
    {
        var normalizedDeviceId = string.IsNullOrWhiteSpace(deviceId) ? null : deviceId.Trim();
        if (_store.TryGetValue(userId, out var u))
        {
            lock (u)
            {
                if (platform == LoginPlatform.Game)
                {
                    u.IsGameOnline = true;
                    u.GameLastSeenAt = lastLogin;
                    u.ActiveGameSessionId = sessionId;
                    u.ActiveGameDeviceId = normalizedDeviceId;
                }
                else
                {
                    u.IsWebOnline = true;
                    u.WebLastSeenAt = lastLogin;
                    u.ActiveWebSessionId = sessionId;
                    u.ActiveWebDeviceId = normalizedDeviceId;
                }
                u.LastLogin = lastLogin;
            }
        }
        return Task.CompletedTask;
    }

    public Task SetOfflineAsync(string userId, string platform, string? sessionId = null)
    {
        if (_store.TryGetValue(userId, out var u))
        {
            lock (u)
            {
                if (platform == LoginPlatform.Game)
                {
                    if (sessionId == null || (!string.IsNullOrEmpty(u.ActiveGameSessionId) && u.ActiveGameSessionId == sessionId))
                    {
                        u.IsGameOnline = false;
                        u.GameLastSeenAt = null;
                        u.ActiveGameSessionId = null;
                        u.ActiveGameDeviceId = null;
                    }
                }
                else
                {
                    if (sessionId == null || (!string.IsNullOrEmpty(u.ActiveWebSessionId) && u.ActiveWebSessionId == sessionId))
                    {
                        u.IsWebOnline = false;
                        u.WebLastSeenAt = null;
                        u.ActiveWebSessionId = null;
                        u.ActiveWebDeviceId = null;
                    }
                }
            }
        }
        return Task.CompletedTask;
    }

    public Task<bool> UpdateHeartbeatAsync(string userId, string platform, string? sessionId, DateTime timestamp)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || !_store.TryGetValue(userId, out var u)) return Task.FromResult(false);
        lock (u)
        {
            if (!string.Equals(u.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase)) return Task.FromResult(false);
            if (platform == LoginPlatform.Game)
            {
                if (!u.IsGameOnline || u.ActiveGameSessionId != sessionId) return Task.FromResult(false);
                u.GameLastSeenAt = timestamp;
                return Task.FromResult(true);
            }
            if (!u.IsWebOnline || u.ActiveWebSessionId != sessionId) return Task.FromResult(false);
            u.WebLastSeenAt = timestamp;
            return Task.FromResult(true);
        }
    }

    public Task<bool> IsSessionActiveAsync(string userId, string platform, string sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || !_store.TryGetValue(userId, out var u)) return Task.FromResult(false);
        lock (u)
        {
            if (!string.Equals(u.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase)) return Task.FromResult(false);
            return Task.FromResult(platform == LoginPlatform.Game
                ? u.IsGameOnline && u.ActiveGameSessionId == sessionId
                : u.IsWebOnline && u.ActiveWebSessionId == sessionId);
        }
    }

    public Task<User?> ActivateUserAsync(
        string userId,
        string? platform = null,
        string? sessionId = null,
        DateTime? activatedAt = null,
        string defaultItemKey = DefaultSkins.DefaultCharacterId)
    {
        if (!_store.TryGetValue(userId, out var u)) return Task.FromResult<User?>(null);
        lock (u)
        {
            u.IsEmailVerified = true;
            u.Status = "ACTIVE";
            u.OwnedItemKeys ??= new List<string>();
            var normalizedKey = defaultItemKey.Trim().ToLowerInvariant();
            if (!u.OwnedItemKeys.Contains(normalizedKey, StringComparer.OrdinalIgnoreCase))
            {
                u.OwnedItemKeys.Add(normalizedKey);
            }

            if (!string.IsNullOrWhiteSpace(platform) && !string.IsNullOrWhiteSpace(sessionId))
            {
                var now = activatedAt ?? DateTime.UtcNow;
                u.LastLogin = now;
                if (LoginPlatform.Normalize(platform) == LoginPlatform.Game)
                {
                    u.IsGameOnline = true;
                    u.GameLastSeenAt = now;
                    u.ActiveGameSessionId = sessionId;
                }
                else
                {
                    u.IsWebOnline = true;
                    u.WebLastSeenAt = now;
                    u.ActiveWebSessionId = sessionId;
                }
            }
            return Task.FromResult<User?>(u);
        }
    }

    public Task<bool> UpdatePasswordAndRevokeSessionsAsync(string userId, string hashedPassword)
    {
        if (!_store.TryGetValue(userId, out var u)) return Task.FromResult(false);
        lock (u)
        {
            u.Password = hashedPassword;
            u.IsWebOnline = false;
            u.IsGameOnline = false;
            u.WebLastSeenAt = null;
            u.GameLastSeenAt = null;
            u.ActiveWebSessionId = null;
            u.ActiveGameSessionId = null;
            u.ActiveWebDeviceId = null;
            u.ActiveGameDeviceId = null;
            return Task.FromResult(true);
        }
    }

    public Task<User?> UpdateProfileFieldsAsync(string userId, string? displayName, string? bio)
    {
        if (!_store.TryGetValue(userId, out var u)) return Task.FromResult<User?>(null);
        lock (u)
        {
            if (displayName != null) u.DisplayName = displayName.Trim();
            if (bio != null) u.Bio = bio.Trim();
            return Task.FromResult<User?>(u);
        }
    }

    public Task<User?> BanUserAndRevokeSessionsAsync(string userId, UserBanInfo banInfo)
    {
        if (!_store.TryGetValue(userId, out var u)) return Task.FromResult<User?>(null);
        lock (u)
        {
            u.Status = "BANNED";
            u.BanInfo = banInfo;
            u.IsWebOnline = false;
            u.IsGameOnline = false;
            u.WebLastSeenAt = null;
            u.GameLastSeenAt = null;
            u.ActiveWebSessionId = null;
            u.ActiveGameSessionId = null;
            u.ActiveWebDeviceId = null;
            u.ActiveGameDeviceId = null;
            return Task.FromResult<User?>(u);
        }
    }

    public Task<User?> UnbanUserAsync(string userId)
    {
        if (!_store.TryGetValue(userId, out var u)) return Task.FromResult<User?>(null);
        lock (u)
        {
            u.Status = "ACTIVE";
            u.BanInfo = null;
            return Task.FromResult<User?>(u);
        }
    }

    public Task<User?> AdminUpdateUserFieldsAsync(string userId, string? role, string? status, string? displayName, string? bio, bool revokeSessions = false)
    {
        if (!_store.TryGetValue(userId, out var u)) return Task.FromResult<User?>(null);
        lock (u)
        {
            var shouldRevoke = revokeSessions;
            if (!string.IsNullOrWhiteSpace(role))
            {
                var r = role.Trim().ToLowerInvariant();
                if (r == "admin" || r == "user") u.Role = r;
            }
            if (!string.IsNullOrWhiteSpace(status))
            {
                var s = status.Trim().ToUpperInvariant();
                if (s == "ACTIVE" || s == "PENDING" || s == "BANNED")
                {
                    u.Status = s;
                    if (s == "BANNED")
                    {
                        shouldRevoke = true;
                    }
                    else
                    {
                        u.BanInfo = null;
                    }
                }
            }
            if (shouldRevoke)
            {
                u.IsWebOnline = false;
                u.IsGameOnline = false;
                u.WebLastSeenAt = null;
                u.GameLastSeenAt = null;
                u.ActiveWebSessionId = null;
                u.ActiveGameSessionId = null;
                u.ActiveWebDeviceId = null;
                u.ActiveGameDeviceId = null;
            }
            if (bio != null) u.Bio = bio;
            if (!string.IsNullOrWhiteSpace(displayName)) u.DisplayName = displayName.Trim();
            return Task.FromResult<User?>(u);
        }
    }

    public Task DeleteAsync(string id)
    {
        _store.TryRemove(id, out _);
        return Task.CompletedTask;
    }

    public Task<bool> AddOwnedItemKeyAsync(string userId, string itemKey, decimal spentAmount = 0, IClientSessionHandle? session = null)
    {
        if (!_store.TryGetValue(userId, out var u)) return Task.FromResult(false);
        u.OwnedItemKeys ??= new List<string>();
        var normalizedKey = itemKey.Trim().ToLowerInvariant();
        // Atomic guard: never double-credit TotalSpent/OrderCount if user already owns itemKey.
        if (u.OwnedItemKeys.Contains(normalizedKey, StringComparer.OrdinalIgnoreCase))
        {
            return Task.FromResult(false);
        }
        u.OwnedItemKeys.Add(normalizedKey);
        u.TotalSpent += spentAmount;
        u.OrderCount++;
        return Task.FromResult(true);
    }

    public Task<bool> GrantFreeItemKeyAsync(string userId, string itemKey, IClientSessionHandle? session = null)
    {
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(itemKey))
            return Task.FromResult(false);
        if (!_store.TryGetValue(userId, out var u)) return Task.FromResult(false);

        lock (u)
        {
            u.OwnedItemKeys ??= new List<string>();
            var normalizedKey = itemKey.Trim().ToLowerInvariant();
            if (u.OwnedItemKeys.Contains(normalizedKey, StringComparer.OrdinalIgnoreCase))
            {
                return Task.FromResult(false);
            }
            // Free gift: ONLY add to OwnedItemKeys; NEVER modify TotalSpent or OrderCount.
            u.OwnedItemKeys.Add(normalizedKey);
            return Task.FromResult(true);
        }
    }

    internal Dictionary<string, (List<string> Owned, decimal Spent, int Orders)> CreateSnapshot() =>
        _store.ToDictionary(
            kv => kv.Key,
            kv => (new List<string>(kv.Value.OwnedItemKeys ?? new List<string>()), kv.Value.TotalSpent, kv.Value.OrderCount));

    internal void RestoreSnapshot(Dictionary<string, (List<string> Owned, decimal Spent, int Orders)> snapshot)
    {
        foreach (var (id, state) in snapshot)
        {
            if (_store.TryGetValue(id, out var u))
            {
                u.OwnedItemKeys = new List<string>(state.Owned);
                u.TotalSpent = state.Spent;
                u.OrderCount = state.Orders;
            }
        }
    }

    public Task<bool> HasItemAsync(string userId, string itemKey) =>
        Task.FromResult(_store.TryGetValue(userId, out var u) && u.OwnedItemKeys.Contains(itemKey, StringComparer.OrdinalIgnoreCase));

    public Task<long> EnsureDefaultSkinForAllUsersAsync(string defaultItemKey = DefaultSkins.DefaultCharacterId)
    {
        long count = 0;
        foreach (var u in _store.Values)
        {
            u.OwnedItemKeys ??= new List<string>();
            if (!u.OwnedItemKeys.Contains(defaultItemKey, StringComparer.OrdinalIgnoreCase))
            {
                u.OwnedItemKeys.Add(defaultItemKey);
                count++;
            }
        }
        return Task.FromResult(count);
    }

    public Task<bool> EnsureUserHasDefaultSkinAsync(User user, string defaultItemKey = DefaultSkins.DefaultCharacterId)
    {
        user.OwnedItemKeys ??= new List<string>();
        if (!user.OwnedItemKeys.Contains(defaultItemKey, StringComparer.OrdinalIgnoreCase))
        {
            user.OwnedItemKeys.Add(defaultItemKey);
            return Task.FromResult(true);
        }
        return Task.FromResult(false);
    }

    public Task<(List<User> Items, long TotalCount)> GetUsersAsync(int page, int limit, string? search = null, string? status = null)
    {
        IEnumerable<User> q = _store.Values;
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(u => string.Equals(u.Status, status, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(search)) q = q.Where(u => u.Username.Contains(search, StringComparison.OrdinalIgnoreCase) || u.Email.Contains(search, StringComparison.OrdinalIgnoreCase));
        var list = q.OrderByDescending(u => u.CreatedAt).ThenByDescending(u => u.Id, StringComparer.Ordinal).ToList();
        return Task.FromResult((list.Skip((page - 1) * limit).Take(limit).ToList(), (long)list.Count));
    }

    public Task<long> GetTotalUsersCountAsync() => Task.FromResult((long)_store.Count);
    public Task<long> GetActiveNonAdminUsersCountAsync() =>
        Task.FromResult((long)_store.Values.Count(u =>
            !string.Equals(u.Status, "PENDING", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(u.Role, "admin", StringComparison.OrdinalIgnoreCase)));
    public Task<long> GetPayingUsersCountAsync() => Task.FromResult((long)_store.Values.Count(u => u.TotalSpent > 0));
    public Task<Dictionary<string, long>> GetDailyNewUsersAsync(DateTime startUtc, string timeZoneOffset = "+07:00")
    {
        var offset = TimeSpan.FromHours(7);
        var dict = _store.Values
            .Where(u => u.CreatedAt >= startUtc)
            .GroupBy(u => new DateTimeOffset(DateTime.SpecifyKind(u.CreatedAt, DateTimeKind.Utc)).ToOffset(offset).ToString("yyyy-MM-dd"))
            .ToDictionary(g => g.Key, g => g.LongCount(), StringComparer.Ordinal);
        return Task.FromResult(dict);
    }
    public Task<List<User>> GetRecentUsersAsync(int limit) =>
        Task.FromResult(_store.Values.OrderByDescending(u => u.CreatedAt).ThenByDescending(u => u.Id, StringComparer.Ordinal).Take(limit).ToList());

    public Task<List<User>> GetByIdsAsync(IReadOnlyCollection<string> ids)
    {
        var set = ids.Where(id => !string.IsNullOrWhiteSpace(id)).ToHashSet(StringComparer.Ordinal);
        return Task.FromResult(_store.Values.Where(u => u.Id != null && set.Contains(u.Id)).ToList());
    }

    public Task<List<User>> SearchActiveByUsernameAsync(string keyword, string excludeUserId, int limit)
    {
        var clean = (keyword ?? string.Empty).Trim();
        if (clean.Length < 2) return Task.FromResult(new List<User>());
        var safeLimit = Math.Clamp(limit, 1, 20);
        return Task.FromResult(_store.Values
            .Where(u =>
                string.Equals(u.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(u.Id, excludeUserId, StringComparison.Ordinal) &&
                u.Username.Contains(clean, StringComparison.OrdinalIgnoreCase))
            .OrderBy(u => u.Username, StringComparer.OrdinalIgnoreCase)
            .Take(safeLimit)
            .ToList());
    }
}

public class InMemoryOtpTokenRepository : IOtpTokenRepository
{
    private readonly ConcurrentDictionary<string, OtpToken> _store = new();
    private readonly object _lock = new();
    private static string Key(string userId, string purpose) => $"{userId}:{purpose}";

    public Task<OtpToken?> GetAsync(string userId, string purpose) =>
        Task.FromResult(_store.TryGetValue(Key(userId, purpose), out var t) ? t : null);

    public Task UpsertAsync(OtpToken token)
    {
        lock (_lock)
        {
            _store[Key(token.UserId, token.Purpose)] = token;
        }
        return Task.CompletedTask;
    }

    public Task IncrementAttemptsAsync(string userId, string purpose)
    {
        lock (_lock)
        {
            if (_store.TryGetValue(Key(userId, purpose), out var t)) t.Attempts++;
        }
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string userId, string purpose)
    {
        lock (_lock)
        {
            _store.TryRemove(Key(userId, purpose), out _);
        }
        return Task.CompletedTask;
    }

    public Task DeleteByUserIdAsync(string userId)
    {
        lock (_lock)
        {
            foreach (var k in _store.Keys.Where(k => k.StartsWith(userId + ":")).ToList())
                _store.TryRemove(k, out _);
        }
        return Task.CompletedTask;
    }

    public Task<OtpConsumeStatus> ValidateAndConsumeAtomicAsync(
        string userId,
        string purpose,
        string inputCode,
        DateTime utcNow,
        int maxAttempts,
        bool deleteOnSuccess = true)
    {
        var trimmed = inputCode?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed))
        {
            return Task.FromResult(OtpConsumeStatus.InvalidCode);
        }

        lock (_lock)
        {
            var key = Key(userId, purpose);
            if (!_store.TryGetValue(key, out var token))
            {
                return Task.FromResult(OtpConsumeStatus.NotFoundOrExpired);
            }

            if (token.Attempts >= maxAttempts)
            {
                _store.TryRemove(key, out _);
                return Task.FromResult(OtpConsumeStatus.LockedOut);
            }

            if (token.ExpiresAt <= utcNow || string.IsNullOrWhiteSpace(token.Code))
            {
                return Task.FromResult(OtpConsumeStatus.NotFoundOrExpired);
            }

            if (string.Equals(token.Code, trimmed, StringComparison.Ordinal))
            {
                if (deleteOnSuccess)
                {
                    _store.TryRemove(key, out _);
                }
                return Task.FromResult(OtpConsumeStatus.Success);
            }

            token.Attempts++;
            if (token.Attempts >= maxAttempts)
            {
                _store.TryRemove(key, out _);
                return Task.FromResult(OtpConsumeStatus.LockedOut);
            }

            return Task.FromResult(OtpConsumeStatus.InvalidCode);
        }
    }
}

public class InMemorySsoCodeRepository : ISsoCodeRepository
{
    private readonly ConcurrentDictionary<string, SsoCode> _store = new();
    private readonly object _lock = new();

    public Task CreateAsync(SsoCode ssoCode)
    {
        ssoCode.Id ??= ObjectId.GenerateNewId().ToString();
        _store[ssoCode.Code] = ssoCode;
        return Task.CompletedTask;
    }

    public Task<SsoCode?> ConsumeAsync(string code, DateTime utcNow)
    {
        if (string.IsNullOrWhiteSpace(code)) return Task.FromResult<SsoCode?>(null);
        lock (_lock)
        {
            if (_store.TryRemove(code.Trim(), out var item) && item.ExpiresAt > utcNow)
            {
                return Task.FromResult<SsoCode?>(item);
            }
            return Task.FromResult<SsoCode?>(null);
        }
    }
}

public class InMemoryAdminAuditLogRepository : IAdminAuditLogRepository
{
    private readonly ConcurrentQueue<AdminAuditLog> _logs = new();

    public Task CreateAsync(AdminAuditLog log)
    {
        log.Id ??= ObjectId.GenerateNewId().ToString();
        if (log.CreatedAt == default) log.CreatedAt = DateTime.UtcNow;
        _logs.Enqueue(log);
        return Task.CompletedTask;
    }

    public Task<List<AdminAuditLog>> GetByTargetUserIdAsync(string targetUserId, int limit = 50) =>
        Task.FromResult(_logs.Where(l => l.TargetUserId == targetUserId)
            .OrderByDescending(l => l.CreatedAt)
            .ThenByDescending(l => l.Id, StringComparer.Ordinal)
            .Take(limit)
            .ToList());

    public Task<List<AdminAuditLog>> GetRecentAsync(int limit = 50) =>
        Task.FromResult(_logs
            .OrderByDescending(l => l.CreatedAt)
            .ThenByDescending(l => l.Id, StringComparer.Ordinal)
            .Take(limit)
            .ToList());

    public Task<(List<AdminAuditLog> Items, long TotalCount)> GetPagedAsync(
        string? action = null,
        string? adminId = null,
        string? targetId = null,
        DateTime? fromUtc = null,
        DateTime? toUtc = null,
        int page = 1,
        int limit = 20)
    {
        var safePage = Math.Max(1, page);
        var safeLimit = Math.Clamp(limit, 1, 100);

        IEnumerable<AdminAuditLog> q = _logs;
        if (!string.IsNullOrWhiteSpace(action) && !string.Equals(action.Trim(), "all", StringComparison.OrdinalIgnoreCase))
            q = q.Where(l => string.Equals(l.Action, action.Trim(), StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(adminId))
            q = q.Where(l => string.Equals(l.AdminId, adminId.Trim(), StringComparison.Ordinal));
        if (!string.IsNullOrWhiteSpace(targetId))
            q = q.Where(l => string.Equals(l.TargetUserId, targetId.Trim(), StringComparison.Ordinal));
        if (fromUtc.HasValue)
            q = q.Where(l => l.CreatedAt >= fromUtc.Value.ToUniversalTime());
        if (toUtc.HasValue)
            q = q.Where(l => l.CreatedAt <= toUtc.Value.ToUniversalTime());

        var ordered = q
            .OrderByDescending(l => l.CreatedAt)
            .ThenByDescending(l => l.Id, StringComparer.Ordinal)
            .ToList();

        return Task.FromResult((ordered.Skip((safePage - 1) * safeLimit).Take(safeLimit).ToList(), ordered.LongCount()));
    }
}

public class InMemoryPaymentRepository : IPaymentRepository
{
    private readonly ConcurrentDictionary<long, Payment> _store = new();
    private readonly object _lock = new();

    public void Seed(Payment payment)
    {
        payment.Id ??= ObjectId.GenerateNewId().ToString();
        if (payment.CreatedAt == default) payment.CreatedAt = DateTime.UtcNow;
        payment.ExpiryTime ??= payment.CreatedAt.Add(Payment.PendingDuration);
        _store[payment.OrderCode] = payment;
    }

    public Task<Payment> CreateAsync(Payment payment, IClientSessionHandle? session = null)
    {
        payment.Id ??= ObjectId.GenerateNewId().ToString();
        if (payment.CreatedAt == default) payment.CreatedAt = DateTime.UtcNow;
        payment.ExpiryTime ??= payment.CreatedAt.Add(Payment.PendingDuration);
        _store[payment.OrderCode] = payment;
        return Task.FromResult(payment);
    }

    public Task<Payment?> GetByIdAsync(string id) =>
        Task.FromResult(_store.Values.FirstOrDefault(p => p.Id == id));

    public Task<Payment?> GetByOrderCodeAsync(long orderCode, IClientSessionHandle? session = null) =>
        Task.FromResult(_store.TryGetValue(orderCode, out var p) ? p : null);

    public Task<Payment?> GetByOrderCodeForUserAsync(long orderCode, string userId) =>
        Task.FromResult(_store.TryGetValue(orderCode, out var p) && p.UserId == userId ? p : null);

    public Task<Payment?> GetActivePendingByUserAndItemAsync(string userId, string itemKey, DateTime utcNow, IClientSessionHandle? session = null)
    {
        var normalizedKey = itemKey.Trim().ToLowerInvariant();
        lock (_lock)
        {
            foreach (var stale in _store.Values.Where(p =>
                p.UserId == userId &&
                string.Equals(p.ItemKey, normalizedKey, StringComparison.OrdinalIgnoreCase) &&
                PaymentStatus.IsPending(p.Status) &&
                p.IsExpired(utcNow)))
            {
                stale.Status = PaymentStatus.Failed;
                stale.Note = PaymentRepository.ExpiredNote;
            }

            var active = _store.Values
                .Where(p =>
                    p.UserId == userId &&
                    string.Equals(p.ItemKey, normalizedKey, StringComparison.OrdinalIgnoreCase) &&
                    PaymentStatus.IsPending(p.Status) &&
                    !p.IsExpired(utcNow))
                .OrderByDescending(p => p.CreatedAt)
                .ThenByDescending(p => p.Id, StringComparer.Ordinal)
                .FirstOrDefault();

            return Task.FromResult(active);
        }
    }

    public Task<List<Payment>> GetByUserIdAsync(string userId) =>
        Task.FromResult(_store.Values
            .Where(p => p.UserId == userId)
            .OrderByDescending(p => p.CreatedAt)
            .ThenByDescending(p => p.Id, StringComparer.Ordinal)
            .ToList());

    public Task<(List<Payment> Items, long TotalCount)> GetByUserIdPagedAsync(string userId, int page, int limit)
    {
        var safePage = Math.Max(1, page);
        var safeLimit = Math.Clamp(limit, 1, 100);
        var ordered = _store.Values
            .Where(p => p.UserId == userId)
            .OrderByDescending(p => p.CreatedAt)
            .ThenByDescending(p => p.Id, StringComparer.Ordinal)
            .ToList();
        return Task.FromResult((ordered.Skip((safePage - 1) * safeLimit).Take(safeLimit).ToList(), ordered.LongCount()));
    }

    public Task<bool> MarkPaidAsync(long orderCode, string? reference, string? note = null, IClientSessionHandle? session = null)
    {
        lock (_lock)
        {
            if (!_store.TryGetValue(orderCode, out var p) || !PaymentStatus.IsPending(p.Status))
                return Task.FromResult(false);

            p.Status = PaymentStatus.Paid;
            p.TransactionRef = reference;
            p.PaidAt = DateTime.UtcNow;
            if (!string.IsNullOrWhiteSpace(note)) p.Note = note;
            return Task.FromResult(true);
        }
    }

    public Task<bool> MarkFailedAsync(long orderCode, string? note = null, IClientSessionHandle? session = null)
    {
        lock (_lock)
        {
            if (!_store.TryGetValue(orderCode, out var p) || !PaymentStatus.IsPending(p.Status))
                return Task.FromResult(false);

            p.Status = PaymentStatus.Failed;
            p.Note = string.IsNullOrWhiteSpace(note) ? "Giao dịch thanh toán thất bại" : note;
            return Task.FromResult(true);
        }
    }

    public Task<bool> ExpireIfPastDueAsync(long orderCode, DateTime utcNow, IClientSessionHandle? session = null)
    {
        lock (_lock)
        {
            if (!_store.TryGetValue(orderCode, out var p) || !PaymentStatus.IsPending(p.Status) || !p.IsExpired(utcNow))
                return Task.FromResult(false);

            p.Status = PaymentStatus.Failed;
            p.Note = PaymentRepository.ExpiredNote;
            return Task.FromResult(true);
        }
    }

    public Task<long> ExpirePendingPaymentsAsync(DateTime utcNow, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            long count = 0;
            foreach (var p in _store.Values)
            {
                if (PaymentStatus.IsPending(p.Status) && p.IsExpired(utcNow))
                {
                    p.Status = PaymentStatus.Failed;
                    p.Note = PaymentRepository.ExpiredNote;
                    count++;
                }
            }
            return Task.FromResult(count);
        }
    }

    public Task<bool> UpdateCheckoutDetailsAsync(long orderCode, string checkoutUrl, string? paymentLinkId, string? qrCode = null)
    {
        lock (_lock)
        {
            if (!_store.TryGetValue(orderCode, out var p) || !PaymentStatus.IsPending(p.Status))
                return Task.FromResult(false);

            p.CheckoutUrl = checkoutUrl;
            p.PaymentLinkId = paymentLinkId;
            p.QrCode = qrCode;
            return Task.FromResult(true);
        }
    }

    public Task<bool> UpdateStatusAsync(long orderCode, string status)
    {
        lock (_lock)
        {
            if (!_store.TryGetValue(orderCode, out var p) || !PaymentStatus.IsPending(p.Status))
                return Task.FromResult(false);

            p.Status = status;
            return Task.FromResult(true);
        }
    }

    public Task<bool> CancelOrderAsync(string idOrOrderCode, string? note = null)
    {
        lock (_lock)
        {
            var payment = _store.Values.FirstOrDefault(p => p.Id == idOrOrderCode || p.OrderCode.ToString() == idOrOrderCode);
            if (payment == null || !PaymentStatus.IsPending(payment.Status))
                return Task.FromResult(false);

            var utcNow = DateTime.UtcNow;
            if (payment.IsExpired(utcNow))
            {
                payment.Status = PaymentStatus.Failed;
                payment.Note = PaymentRepository.ExpiredNote;
                return Task.FromResult(false);
            }

            payment.Status = PaymentStatus.Cancelled;
            payment.Note = note ?? "Hủy đơn bởi Admin";
            return Task.FromResult(true);
        }
    }

    public Task<(List<Payment> Items, long TotalCount)> GetOrdersAsync(int page, int limit, string? search = null, string? status = null)
    {
        IEnumerable<Payment> q = _store.Values;
        if (!string.IsNullOrWhiteSpace(status) && !string.Equals(status, "all", StringComparison.OrdinalIgnoreCase))
            q = q.Where(p => string.Equals(p.Status, status, StringComparison.OrdinalIgnoreCase));
        var list = q.ToList();
        return Task.FromResult((list.Skip((page - 1) * limit).Take(limit).ToList(), (long)list.Count));
    }

    public Task<List<Payment>> GetRecentPaymentsAsync(int limit) =>
        Task.FromResult(_store.Values
            .OrderByDescending(p => p.PaidAt ?? p.CreatedAt)
            .ThenByDescending(p => p.Id, StringComparer.Ordinal)
            .Take(limit)
            .ToList());

    public int GetStoreStatsCallCount { get; private set; }
    public int GetAllPaymentsCallCount { get; private set; }

    public Task<List<Payment>> GetAllPaymentsAsync()
    {
        GetAllPaymentsCallCount++;
        return Task.FromResult(_store.Values.ToList());
    }

    public Task<PaymentAggregateStats> GetStoreStatsAsync()
    {
        GetStoreStatsCallCount++;
        var values = _store.Values.ToList();
        var successOrders = values.Where(p => PaymentStatus.IsSuccess(p.Status)).ToList();
        return Task.FromResult(new PaymentAggregateStats
        {
            TotalOrders = values.Count,
            TotalRevenue = successOrders.Sum(p => p.Amount),
            SuccessOrders = successOrders.Count,
            PendingOrders = values.Count(p => PaymentStatus.IsPending(p.Status)),
            CancelledOrders = values.Count(p => PaymentStatus.IsCancelled(p.Status)),
            FailedOrders = values.Count(p => PaymentStatus.IsFailed(p.Status)),
            PayingUsersCount = successOrders.Select(p => p.UserId).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).LongCount()
        });
    }

    public Task<Dictionary<string, decimal>> GetDailyRevenueAsync(DateTime startUtc, string timeZoneOffset = "+07:00")
    {
        var offset = TimeSpan.FromHours(7);
        var dict = _store.Values
            .Where(p => PaymentStatus.IsSuccess(p.Status) && (p.PaidAt ?? p.CreatedAt) >= startUtc)
            .GroupBy(p => new DateTimeOffset(DateTime.SpecifyKind(p.PaidAt ?? p.CreatedAt, DateTimeKind.Utc)).ToOffset(offset).ToString("yyyy-MM-dd"))
            .ToDictionary(g => g.Key, g => g.Sum(p => p.Amount), StringComparer.Ordinal);
        return Task.FromResult(dict);
    }

    internal Dictionary<long, (string Status, string? Ref, DateTime? PaidAt, string? Note)> CreateSnapshot() =>
        _store.ToDictionary(kv => kv.Key, kv => (kv.Value.Status, kv.Value.TransactionRef, kv.Value.PaidAt, kv.Value.Note));

    internal void RestoreSnapshot(Dictionary<long, (string Status, string? Ref, DateTime? PaidAt, string? Note)> snapshot)
    {
        lock (_lock)
        {
            foreach (var key in _store.Keys.ToList())
            {
                if (!snapshot.ContainsKey(key))
                {
                    _store.TryRemove(key, out _);
                }
            }
            foreach (var (code, state) in snapshot)
            {
                if (_store.TryGetValue(code, out var p))
                {
                    p.Status = state.Status;
                    p.TransactionRef = state.Ref;
                    p.PaidAt = state.PaidAt;
                    p.Note = state.Note;
                }
            }
        }
    }
}

public class InMemorySkinRepository : ISkinRepository
{
    private readonly ConcurrentDictionary<string, Skin> _store = new();
    private readonly object _lock = new();
    public int GetActiveCallCount { get; private set; }
    public int GetPagedCallCount { get; private set; }

    public void Seed(Skin skin)
    {
        skin.Id ??= ObjectId.GenerateNewId().ToString();
        if (skin.Version <= 0) skin.Version = 1;
        _store[skin.Id] = skin;
    }

    public Task<List<Skin>> GetAllAsync() => Task.FromResult(
        _store.Values
            .OrderByDescending(s => s.CreatedAt)
            .ThenByDescending(s => s.Id, StringComparer.Ordinal)
            .ToList());

    public Task<List<Skin>> GetActiveAsync()
    {
        GetActiveCallCount++;
        return Task.FromResult(
            _store.Values
                .Where(s => string.Equals(s.Status, "active", StringComparison.OrdinalIgnoreCase))
                .OrderBy(s => s.SortOrder)
                .ThenByDescending(s => s.CreatedAt)
                .ThenByDescending(s => s.Id, StringComparer.Ordinal)
                .ToList());
    }

    public Task<(List<Skin> Items, long TotalCount)> GetPagedAsync(
        string? status = null,
        string? search = null,
        int page = 1,
        int limit = 50)
    {
        GetPagedCallCount++;
        var safePage = Math.Max(1, page);
        var safeLimit = Math.Clamp(limit, 1, 100);

        IEnumerable<Skin> query = _store.Values;
        if (!string.IsNullOrWhiteSpace(status) &&
            !string.Equals(status.Trim(), "all", StringComparison.OrdinalIgnoreCase))
        {
            var normalizedStatus = status.Trim().ToLowerInvariant();
            query = query.Where(s => string.Equals(s.Status, normalizedStatus, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var escaped = System.Text.RegularExpressions.Regex.Escape(search.Trim());
            var regex = new System.Text.RegularExpressions.Regex(escaped, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            query = query.Where(s =>
                (!string.IsNullOrEmpty(s.Name) && regex.IsMatch(s.Name)) ||
                (!string.IsNullOrEmpty(s.ItemKey) && regex.IsMatch(s.ItemKey)) ||
                (!string.IsNullOrEmpty(s.Description) && regex.IsMatch(s.Description)));
        }

        var ordered = query
            .OrderByDescending(s => s.CreatedAt)
            .ThenByDescending(s => s.Id, StringComparer.Ordinal)
            .ToList();

        var total = ordered.LongCount();
        var items = ordered.Skip((safePage - 1) * safeLimit).Take(safeLimit).ToList();
        return Task.FromResult((items, total));
    }

    public Task<(long ActiveCount, long TotalCount)> GetSkinCountsAsync()
    {
        var values = _store.Values.ToList();
        long active = values.Count(s => string.Equals(s.Status, "active", StringComparison.OrdinalIgnoreCase));
        return Task.FromResult((active, (long)values.Count));
    }

    public Task<Skin?> GetByIdAsync(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return Task.FromResult<Skin?>(null);
        if (_store.TryGetValue(id, out var s)) return Task.FromResult<Skin?>(s);
        return GetByKeyAsync(id);
    }

    public Task<Skin?> GetByKeyAsync(string itemKey, IClientSessionHandle? session = null) =>
        Task.FromResult(_store.Values.FirstOrDefault(s => string.Equals(s.ItemKey, itemKey, StringComparison.OrdinalIgnoreCase)));

    public Task<Skin> CreateAsync(Skin skin)
    {
        skin.Id ??= ObjectId.GenerateNewId().ToString();
        if (skin.Version <= 0) skin.Version = 1;
        _store[skin.Id] = skin;
        return Task.FromResult(skin);
    }

    public Task<Skin?> UpdateCatalogFieldsAsync(string id, SkinCatalogUpdate update)
    {
        lock (_lock)
        {
            if (!_store.TryGetValue(id, out var skin))
                return Task.FromResult<Skin?>(null);

            if (!string.IsNullOrWhiteSpace(update.Name)) skin.Name = update.Name;
            if (!string.IsNullOrWhiteSpace(update.Category)) skin.Category = update.Category;
            if (update.Price.HasValue) skin.Price = update.Price.Value;
            if (!string.IsNullOrWhiteSpace(update.Description)) skin.Description = update.Description;
            if (update.ImageUrls != null) skin.ImageUrls = update.ImageUrls;
            if (update.ImageUrl != null) skin.ImageUrl = update.ImageUrl;
            if (update.ImagePlaceholderText != null) skin.ImagePlaceholderText = update.ImagePlaceholderText;
            if (!string.IsNullOrWhiteSpace(update.Status)) skin.Status = update.Status.Trim().ToLowerInvariant();
            if (update.SortOrder.HasValue) skin.SortOrder = update.SortOrder.Value;

            skin.UpdatedAt = DateTime.UtcNow;
            skin.Version = Math.Max(1, skin.Version) + 1;
            return Task.FromResult<Skin?>(skin);
        }
    }

    public Task<bool> UpdateStatusAsync(string id, string status, DateTime updatedAt)
    {
        lock (_lock)
        {
            if (!_store.TryGetValue(id, out var skin))
                return Task.FromResult(false);

            skin.Status = status.Trim().ToLowerInvariant();
            skin.UpdatedAt = updatedAt;
            skin.Version = Math.Max(1, skin.Version) + 1;
            return Task.FromResult(true);
        }
    }

    public Task DeleteAsync(string id)
    {
        _store.TryRemove(id, out _);
        return Task.CompletedTask;
    }

    public Task IncrementSalesAsync(string itemKey, decimal amount, IClientSessionHandle? session = null)
    {
        lock (_lock)
        {
            var s = _store.Values.FirstOrDefault(x => string.Equals(x.ItemKey, itemKey, StringComparison.OrdinalIgnoreCase));
            if (s != null) { s.SalesCount++; s.Revenue += amount; }
        }
        return Task.CompletedTask;
    }

    internal Dictionary<string, (int SalesCount, decimal Revenue)> CreateSnapshot() =>
        _store.ToDictionary(kv => kv.Key, kv => (kv.Value.SalesCount, kv.Value.Revenue));

    internal void RestoreSnapshot(Dictionary<string, (int SalesCount, decimal Revenue)> snapshot)
    {
        foreach (var (id, state) in snapshot)
        {
            if (_store.TryGetValue(id, out var s))
            {
                s.SalesCount = state.SalesCount;
                s.Revenue = state.Revenue;
            }
        }
    }
}

public class InMemoryMongoTransactionRunner : IMongoTransactionRunner
{
    private readonly InMemoryPaymentRepository _payments;
    private readonly InMemoryUserRepository _users;
    private readonly InMemorySkinRepository _skins;
    private readonly InMemoryRewardTicketRepository? _tickets;
    private readonly SemaphoreSlim _mutex = new(1, 1);

    public int ExecutionCount { get; private set; }
    public int RollbackCount { get; private set; }

    public InMemoryMongoTransactionRunner(
        InMemoryPaymentRepository payments,
        InMemoryUserRepository users,
        InMemorySkinRepository skins,
        InMemoryRewardTicketRepository? tickets = null)
    {
        _payments = payments;
        _users = users;
        _skins = skins;
        _tickets = tickets;
    }

    public async Task<T> ExecuteInTransactionAsync<T>(
        Func<IClientSessionHandle?, CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken = default)
    {
        await _mutex.WaitAsync(cancellationToken);
        try
        {
            ExecutionCount++;
            var paymentSnap = _payments.CreateSnapshot();
            var userSnap = _users.CreateSnapshot();
            var skinSnap = _skins.CreateSnapshot();
            var ticketSnap = _tickets?.CreateSnapshot();

            try
            {
                return await operation(null, cancellationToken);
            }
            catch
            {
                RollbackCount++;
                _payments.RestoreSnapshot(paymentSnap);
                _users.RestoreSnapshot(userSnap);
                _skins.RestoreSnapshot(skinSnap);
                if (ticketSnap != null) _tickets!.RestoreSnapshot(ticketSnap);
                throw;
            }
        }
        finally
        {
            _mutex.Release();
        }
    }

    public async Task ExecuteInTransactionAsync(
        Func<IClientSessionHandle?, CancellationToken, Task> operation,
        CancellationToken cancellationToken = default)
    {
        await ExecuteInTransactionAsync<bool>(async (s, ct) =>
        {
            await operation(s, ct);
            return true;
        }, cancellationToken);
    }
}

public class InMemoryNewsRepository : INewsRepository
{
    private readonly ConcurrentDictionary<string, NewsPost> _store = new();
    public int GetPublishedCallCount { get; private set; }

    public void Seed(NewsPost post)
    {
        post.Id ??= ObjectId.GenerateNewId().ToString();
        _store[post.Id] = post;
    }

    public Task<List<NewsPost>> GetPublishedAsync(string? category = null)
    {
        GetPublishedCallCount++;
        IEnumerable<NewsPost> q = _store.Values.Where(n => string.Equals(n.Status, "published", StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(category) && !string.Equals(category, "all", StringComparison.OrdinalIgnoreCase))
            q = q.Where(n => string.Equals(n.Category, category, StringComparison.OrdinalIgnoreCase));
        return Task.FromResult(q
            .OrderByDescending(n => n.Pinned)
            .ThenByDescending(n => n.CreatedAt)
            .ThenByDescending(n => n.Id, StringComparer.Ordinal)
            .ToList());
    }

    public Task<NewsPost?> GetPublishedByIdAndIncrementViewsAsync(string id)
    {
        if (!ObjectId.TryParse(id, out _)) return Task.FromResult<NewsPost?>(null);
        if (_store.TryGetValue(id, out var p) && string.Equals(p.Status, "published", StringComparison.OrdinalIgnoreCase))
        {
            p.ViewsCount++;
            return Task.FromResult<NewsPost?>(p);
        }
        return Task.FromResult<NewsPost?>(null);
    }

    public Task<NewsPost?> GetByIdAsync(string id) =>
        Task.FromResult(_store.TryGetValue(id, out var p) ? p : null);

    public Task<List<NewsPost>> GetAllAsync(string? category = null, string? status = null, string? search = null)
    {
        var items = FilterAdminNews(category, status, search);
        return Task.FromResult(items);
    }

    public Task<(List<NewsPost> Items, long TotalCount)> GetPagedAsync(
        string? category = null,
        string? status = null,
        string? search = null,
        int page = 1,
        int limit = 50)
    {
        var safePage = Math.Max(1, page);
        var safeLimit = Math.Clamp(limit, 1, 100);
        var all = FilterAdminNews(category, status, search);
        return Task.FromResult((all.Skip((safePage - 1) * safeLimit).Take(safeLimit).ToList(), all.LongCount()));
    }

    private List<NewsPost> FilterAdminNews(string? category, string? status, string? search)
    {
        IEnumerable<NewsPost> q = _store.Values;
        if (!string.IsNullOrWhiteSpace(category) && !string.Equals(category, "all", StringComparison.OrdinalIgnoreCase))
            q = q.Where(n => string.Equals(n.Category, category, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(status) && !string.Equals(status, "all", StringComparison.OrdinalIgnoreCase))
            q = q.Where(n => string.Equals(n.Status, status, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var escaped = System.Text.RegularExpressions.Regex.Escape(search.Trim());
            var regex = new System.Text.RegularExpressions.Regex(escaped, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            q = q.Where(n =>
                (!string.IsNullOrEmpty(n.Title) && regex.IsMatch(n.Title)) ||
                (!string.IsNullOrEmpty(n.Summary) && regex.IsMatch(n.Summary)) ||
                (!string.IsNullOrEmpty(n.Author) && regex.IsMatch(n.Author)));
        }

        return q
            .OrderByDescending(n => n.Pinned)
            .ThenByDescending(n => n.CreatedAt)
            .ThenByDescending(n => n.Id, StringComparer.Ordinal)
            .ToList();
    }

    public Task<NewsPost> CreateAsync(NewsPost newsPost)
    {
        newsPost.Id ??= ObjectId.GenerateNewId().ToString();
        _store[newsPost.Id] = newsPost;
        return Task.FromResult(newsPost);
    }

    public Task<bool> UpdateAsync(NewsPost newsPost)
    {
        if (string.IsNullOrEmpty(newsPost.Id) || !_store.TryGetValue(newsPost.Id, out var existing))
            return Task.FromResult(false);

        // Atomic content-only update: preserve existing ViewsCount and CreatedAt
        existing.Title = newsPost.Title;
        existing.Category = newsPost.Category;
        existing.Author = newsPost.Author;
        existing.AuthorRole = newsPost.AuthorRole;
        existing.Summary = newsPost.Summary;
        existing.BodyText = newsPost.BodyText;
        existing.ImageUrl = newsPost.ImageUrl;
        existing.Status = newsPost.Status;
        existing.Pinned = newsPost.Pinned;
        existing.UpdatedAt = DateTime.UtcNow;
        return Task.FromResult(true);
    }

    public Task<bool> UpdatePinStatusAsync(string id, bool pinned)
    {
        if (!_store.TryGetValue(id, out var p)) return Task.FromResult(false);
        p.Pinned = pinned;
        return Task.FromResult(true);
    }

    public Task<bool> UpdateStatusAsync(string id, string status)
    {
        if (!_store.TryGetValue(id, out var p)) return Task.FromResult(false);
        p.Status = status.ToLowerInvariant();
        return Task.FromResult(true);
    }

    public Task<bool> DeleteAsync(string id) => Task.FromResult(_store.TryRemove(id, out _));
}

public class InMemoryPaymentReconciliationRepository : IPaymentReconciliationRepository
{
    private readonly List<PaymentReconciliation> _records = new();

    public Task<PaymentReconciliation> CreateAsync(PaymentReconciliation record)
    {
        record.Id ??= ObjectId.GenerateNewId().ToString();
        if (record.CreatedAt == default) record.CreatedAt = DateTime.UtcNow;
        lock (_records) { _records.Add(record); }
        return Task.FromResult(record);
    }

    public Task<PaymentReconciliation?> GetByIdAsync(string id, IClientSessionHandle? session = null)
    {
        if (!ObjectId.TryParse(id, out _)) return Task.FromResult<PaymentReconciliation?>(null);
        lock (_records)
        {
            return Task.FromResult(_records.FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.Ordinal)));
        }
    }

    public Task<List<PaymentReconciliation>> GetPendingReviewsAsync(int limit = 50)
    {
        lock (_records)
        {
            return Task.FromResult(_records
                .Where(r => r.NeedsManualReview)
                .OrderByDescending(r => r.CreatedAt)
                .ThenByDescending(r => r.Id, StringComparer.Ordinal)
                .Take(limit)
                .ToList());
        }
    }

    public Task<(List<PaymentReconciliation> Items, long TotalCount, long PendingReviewCount)> GetPagedAsync(
        bool? needsManualReview = null,
        string? search = null,
        int page = 1,
        int limit = 20)
    {
        var safePage = Math.Max(1, page);
        var safeLimit = Math.Clamp(limit, 1, 100);
        lock (_records)
        {
            IEnumerable<PaymentReconciliation> q = _records;
            if (needsManualReview.HasValue)
                q = q.Where(r => r.NeedsManualReview == needsManualReview.Value);

            if (!string.IsNullOrWhiteSpace(search))
            {
                var clean = search.Trim();
                var escaped = System.Text.RegularExpressions.Regex.Escape(clean);
                var regex = new System.Text.RegularExpressions.Regex(escaped, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                var hasOrderCode = long.TryParse(clean, out var parsedCode);

                q = q.Where(r =>
                    (hasOrderCode && r.OrderCode == parsedCode) ||
                    (!string.IsNullOrEmpty(r.UserId) && regex.IsMatch(r.UserId)) ||
                    (!string.IsNullOrEmpty(r.ItemKey) && regex.IsMatch(r.ItemKey)) ||
                    (!string.IsNullOrEmpty(r.WebhookPayloadSummary) && regex.IsMatch(r.WebhookPayloadSummary)));
            }

            var ordered = q
                .OrderByDescending(r => r.CreatedAt)
                .ThenByDescending(r => r.Id, StringComparer.Ordinal)
                .ToList();

            var pendingCount = _records.LongCount(r => r.NeedsManualReview);
            return Task.FromResult((ordered.Skip((safePage - 1) * safeLimit).Take(safeLimit).ToList(), ordered.LongCount(), pendingCount));
        }
    }

    public Task<PaymentReconciliation?> TryResolveAsync(
        string id,
        string resolutionType,
        string resolutionNote,
        string adminId,
        string adminUsername,
        DateTime resolvedAt,
        IClientSessionHandle? session = null)
    {
        if (!ObjectId.TryParse(id, out _)) return Task.FromResult<PaymentReconciliation?>(null);
        lock (_records)
        {
            var record = _records.FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.Ordinal) && r.NeedsManualReview);
            if (record == null) return Task.FromResult<PaymentReconciliation?>(null);

            record.NeedsManualReview = false;
            record.ResolutionType = resolutionType;
            record.ResolutionNote = resolutionNote;
            record.ResolvedByAdminId = adminId;
            record.ResolvedByAdminUsername = adminUsername;
            record.ResolvedAt = resolvedAt;
            return Task.FromResult<PaymentReconciliation?>(record);
        }
    }
}

public class InMemoryDatabaseHealthChecker : IDatabaseHealthChecker
{
    public bool IsHealthy { get; set; } = true;

    public Task<bool> PingAsync(CancellationToken cancellationToken = default)
    {
        if (!IsHealthy)
            throw new TimeoutException("Simulated MongoDB ping timeout.");
        return Task.FromResult(true);
    }
}

public class InMemoryRewardTicketRepository : IRewardTicketRepository
{
    private readonly ConcurrentDictionary<string, RewardTicket> _store = new();
    private readonly object _lock = new();

    public Task<RewardTicket?> GetByIdAsync(string id, IClientSessionHandle? session = null)
    {
        if (!ObjectId.TryParse(id, out _)) return Task.FromResult<RewardTicket?>(null);
        return Task.FromResult(_store.TryGetValue(id, out var t) ? t : null);
    }

    public Task<RewardTicket?> GetByCodeAsync(string code, IClientSessionHandle? session = null)
    {
        if (string.IsNullOrWhiteSpace(code)) return Task.FromResult<RewardTicket?>(null);
        var normalized = code.Trim().ToUpperInvariant();
        return Task.FromResult(_store.Values.FirstOrDefault(t => string.Equals(t.Code, normalized, StringComparison.Ordinal)));
    }

    public Task<RewardTicket?> GetActiveClaimedByUserAsync(string userId, IClientSessionHandle? session = null)
    {
        if (string.IsNullOrWhiteSpace(userId)) return Task.FromResult<RewardTicket?>(null);
        lock (_lock)
        {
            var found = _store.Values.FirstOrDefault(t =>
                string.Equals(t.ClaimedByUserId, userId, StringComparison.Ordinal) &&
                string.Equals(t.Status, RewardTicketStatus.Claimed, StringComparison.Ordinal));
            return Task.FromResult(found);
        }
    }

    public Task<List<RewardTicket>> GetAllActiveClaimedByUserAsync(string userId, IClientSessionHandle? session = null)
    {
        if (string.IsNullOrWhiteSpace(userId)) return Task.FromResult(new List<RewardTicket>());
        lock (_lock)
        {
            var found = _store.Values
                .Where(t =>
                    string.Equals(t.ClaimedByUserId, userId, StringComparison.Ordinal) &&
                    string.Equals(t.Status, RewardTicketStatus.Claimed, StringComparison.Ordinal))
                .OrderByDescending(t => t.ClaimedAt)
                .ThenByDescending(t => t.Id, StringComparer.Ordinal)
                .ToList();
            return Task.FromResult(found);
        }
    }

    public Task<RewardTicket?> TryTransferOwnershipAsync(
        string? ticketId,
        string? code,
        string fromUserId,
        string fromUsername,
        string toUserId,
        string toUsername,
        DateTime transferredAt,
        IClientSessionHandle? session = null)
    {
        lock (_lock)
        {
            RewardTicket? ticket = null;
            if (!string.IsNullOrWhiteSpace(ticketId) && ObjectId.TryParse(ticketId.Trim(), out _))
            {
                _store.TryGetValue(ticketId.Trim(), out ticket);
            }
            else if (!string.IsNullOrWhiteSpace(code))
            {
                var normalized = code.Trim().ToUpperInvariant();
                ticket = _store.Values.FirstOrDefault(t => string.Equals(t.Code, normalized, StringComparison.Ordinal));
            }

            if (ticket is null ||
                !string.Equals(ticket.Status, RewardTicketStatus.Claimed, StringComparison.Ordinal) ||
                !string.Equals(ticket.ClaimedByUserId, fromUserId, StringComparison.Ordinal))
            {
                return Task.FromResult<RewardTicket?>(null);
            }

            // Enforce Option (b) partial unique index ux_tickets_active_claimed_by_user
            if (_store.Values.Any(t =>
                    !string.Equals(t.Id, ticket.Id, StringComparison.Ordinal) &&
                    string.Equals(t.ClaimedByUserId, toUserId, StringComparison.Ordinal) &&
                    string.Equals(t.Status, RewardTicketStatus.Claimed, StringComparison.Ordinal)))
            {
                throw new TheEmptyRoom.Infrastructure.Exceptions.DuplicateActiveTicketClaimException(
                    "Recipient already holds an active claimed ticket.");
            }

            ticket.ClaimedByUserId = toUserId;
            ticket.ClaimedByUsername = toUsername;
            ticket.ClaimedAt = transferredAt;
            ticket.LastGiftedByUserId = fromUserId;
            ticket.LastGiftedByUsername = fromUsername;
            ticket.LastGiftedAt = transferredAt;
            ticket.TransferCount += 1;
            return Task.FromResult<RewardTicket?>(ticket);
        }
    }

    public Task<RewardTicket?> TryClaimNextAvailableAsync(string userId, string username)
    {
        lock (_lock)
        {
            // Enforce partial unique index ux_tickets_active_claimed_by_user
            if (_store.Values.Any(t =>
                    string.Equals(t.ClaimedByUserId, userId, StringComparison.Ordinal) &&
                    string.Equals(t.Status, RewardTicketStatus.Claimed, StringComparison.Ordinal)))
            {
                throw new TheEmptyRoom.Infrastructure.Exceptions.DuplicateActiveTicketClaimException(
                    "User already holds an active claimed ticket.");
            }

            var next = _store.Values
                .Where(t => string.Equals(t.Status, RewardTicketStatus.Available, StringComparison.Ordinal))
                .OrderBy(t => t.CreatedAt)
                .ThenBy(t => t.Id, StringComparer.Ordinal)
                .FirstOrDefault();

            if (next == null) return Task.FromResult<RewardTicket?>(null);

            next.Status = RewardTicketStatus.Claimed;
            next.ClaimedByUserId = userId;
            next.ClaimedByUsername = username;
            next.ClaimedAt = DateTime.UtcNow;
            return Task.FromResult<RewardTicket?>(next);
        }
    }

    public Task<RewardTicket?> TryMarkRedeemedAsync(
        string code,
        string userId,
        string username,
        string itemKey,
        DateTime redeemedAt,
        IClientSessionHandle? session = null)
    {
        var normalizedCode = code.Trim().ToUpperInvariant();
        var normalizedItemKey = itemKey.Trim().ToLowerInvariant();
        lock (_lock)
        {
            var ticket = _store.Values.FirstOrDefault(t =>
                string.Equals(t.Code, normalizedCode, StringComparison.Ordinal) &&
                (string.Equals(t.Status, RewardTicketStatus.Available, StringComparison.Ordinal) ||
                 (string.Equals(t.Status, RewardTicketStatus.Claimed, StringComparison.Ordinal) &&
                  string.Equals(t.ClaimedByUserId, userId, StringComparison.Ordinal))));

            if (ticket == null) return Task.FromResult<RewardTicket?>(null);

            ticket.Status = RewardTicketStatus.Redeemed;
            ticket.RedeemedByUserId = userId;
            ticket.RedeemedByUsername = username;
            ticket.RedeemedAt = redeemedAt;
            ticket.RedeemedItemKey = normalizedItemKey;
            return Task.FromResult<RewardTicket?>(ticket);
        }
    }

    public Task<RewardTicket> InsertAsync(RewardTicket ticket)
    {
        lock (_lock)
        {
            if (_store.Values.Any(t => string.Equals(t.Code, ticket.Code, StringComparison.Ordinal)))
            {
                throw new TheEmptyRoom.Infrastructure.Exceptions.DuplicateTicketCodeException(
                    $"Ticket code '{ticket.Code}' already exists.");
            }

            ticket.Id ??= ObjectId.GenerateNewId().ToString();
            if (ticket.CreatedAt == default) ticket.CreatedAt = DateTime.UtcNow;
            _store[ticket.Id] = ticket;
            return Task.FromResult(ticket);
        }
    }

    public Task<(List<RewardTicket> Items, long TotalCount)> GetPagedAsync(
        string? status = null,
        string? search = null,
        int page = 1,
        int limit = 20)
    {
        var safePage = Math.Max(1, page);
        var safeLimit = Math.Clamp(limit, 1, 100);
        lock (_lock)
        {
            IEnumerable<RewardTicket> q = _store.Values;
            if (!string.IsNullOrWhiteSpace(status) &&
                !string.Equals(status.Trim(), "all", StringComparison.OrdinalIgnoreCase))
            {
                var normalized = status.Trim().ToUpperInvariant();
                q = q.Where(t => string.Equals(t.Status, normalized, StringComparison.Ordinal));
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                var escaped = System.Text.RegularExpressions.Regex.Escape(search.Trim());
                var regex = new System.Text.RegularExpressions.Regex(escaped, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                q = q.Where(t =>
                    (!string.IsNullOrEmpty(t.Code) && regex.IsMatch(t.Code)) ||
                    (!string.IsNullOrEmpty(t.ClaimedByUsername) && regex.IsMatch(t.ClaimedByUsername)) ||
                    (!string.IsNullOrEmpty(t.RedeemedByUsername) && regex.IsMatch(t.RedeemedByUsername)));
            }

            var ordered = q
                .OrderByDescending(t => t.CreatedAt)
                .ThenByDescending(t => t.Id, StringComparer.Ordinal)
                .ToList();

            return Task.FromResult((ordered.Skip((safePage - 1) * safeLimit).Take(safeLimit).ToList(), ordered.LongCount()));
        }
    }

    public Task<RewardTicketStatusSummary> GetStatusSummaryAsync()
    {
        lock (_lock)
        {
            var values = _store.Values.ToList();
            return Task.FromResult(new RewardTicketStatusSummary
            {
                Available = values.Count(t => t.Status == RewardTicketStatus.Available),
                Claimed = values.Count(t => t.Status == RewardTicketStatus.Claimed),
                Redeemed = values.Count(t => t.Status == RewardTicketStatus.Redeemed),
                Revoked = values.Count(t => t.Status == RewardTicketStatus.Revoked)
            });
        }
    }

    public Task<bool> TryRevokeAsync(string id, string? revokedByAdminId = null, DateTime? revokedAt = null, string? revokeReason = null)
    {
        if (!ObjectId.TryParse(id, out _)) return Task.FromResult(false);
        lock (_lock)
        {
            if (!_store.TryGetValue(id, out var ticket)) return Task.FromResult(false);
            if (!RewardTicketStatus.RevocableStatuses.Contains(ticket.Status, StringComparer.Ordinal))
                return Task.FromResult(false);

            ticket.Status = RewardTicketStatus.Revoked;
            ticket.RevokedByAdminId = revokedByAdminId;
            ticket.RevokedAt = revokedAt ?? DateTime.UtcNow;
            if (!string.IsNullOrWhiteSpace(revokeReason))
                ticket.RevokeReason = revokeReason.Trim();
            return Task.FromResult(true);
        }
    }

    public Task<long> RevokeManyByIdsAsync(IReadOnlyCollection<string> ids, string? revokedByAdminId, DateTime revokedAt, string? revokeReason = null)
    {
        var validIds = ids.Where(id => ObjectId.TryParse(id, out _)).Distinct(StringComparer.Ordinal).ToList();
        long modified = 0;
        lock (_lock)
        {
            foreach (var id in validIds)
            {
                if (_store.TryGetValue(id, out var ticket) &&
                    RewardTicketStatus.RevocableStatuses.Contains(ticket.Status, StringComparer.Ordinal))
                {
                    ticket.Status = RewardTicketStatus.Revoked;
                    ticket.RevokedByAdminId = revokedByAdminId;
                    ticket.RevokedAt = revokedAt;
                    if (!string.IsNullOrWhiteSpace(revokeReason))
                        ticket.RevokeReason = revokeReason.Trim();
                    modified++;
                }
            }
        }
        return Task.FromResult(modified);
    }

    public Task<RewardTicketStatusSummary> GetStatusSummaryByIdsAsync(IReadOnlyCollection<string> ids)
    {
        var validIds = ids.Where(id => ObjectId.TryParse(id, out _)).Distinct(StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
        lock (_lock)
        {
            var matched = _store.Values.Where(t => t.Id != null && validIds.Contains(t.Id)).ToList();
            return Task.FromResult(new RewardTicketStatusSummary
            {
                Available = matched.Count(t => t.Status == RewardTicketStatus.Available),
                Claimed = matched.Count(t => t.Status == RewardTicketStatus.Claimed),
                Redeemed = matched.Count(t => t.Status == RewardTicketStatus.Redeemed),
                Revoked = matched.Count(t => t.Status == RewardTicketStatus.Revoked)
            });
        }
    }

    public Task<long> RevokeByBatchIdAsync(string batchId, string? revokedByAdminId, DateTime revokedAt, string? revokeReason = null)
    {
        if (string.IsNullOrWhiteSpace(batchId)) return Task.FromResult(0L);
        var cleanBatch = batchId.Trim();
        long modified = 0;
        lock (_lock)
        {
            foreach (var ticket in _store.Values)
            {
                if (string.Equals(ticket.BatchId, cleanBatch, StringComparison.Ordinal) &&
                    RewardTicketStatus.RevocableStatuses.Contains(ticket.Status, StringComparer.Ordinal))
                {
                    ticket.Status = RewardTicketStatus.Revoked;
                    ticket.RevokedByAdminId = revokedByAdminId;
                    ticket.RevokedAt = revokedAt;
                    if (!string.IsNullOrWhiteSpace(revokeReason))
                        ticket.RevokeReason = revokeReason.Trim();
                    modified++;
                }
            }
        }
        return Task.FromResult(modified);
    }

    public Task<RewardTicketStatusSummary> GetStatusSummaryByBatchIdAsync(string batchId)
    {
        if (string.IsNullOrWhiteSpace(batchId)) return Task.FromResult(new RewardTicketStatusSummary());
        var cleanBatch = batchId.Trim();
        lock (_lock)
        {
            var matched = _store.Values.Where(t => string.Equals(t.BatchId, cleanBatch, StringComparison.Ordinal)).ToList();
            return Task.FromResult(new RewardTicketStatusSummary
            {
                Available = matched.Count(t => t.Status == RewardTicketStatus.Available),
                Claimed = matched.Count(t => t.Status == RewardTicketStatus.Claimed),
                Redeemed = matched.Count(t => t.Status == RewardTicketStatus.Redeemed),
                Revoked = matched.Count(t => t.Status == RewardTicketStatus.Revoked)
            });
        }
    }

    internal Dictionary<string, (string Status, string? ClaimedByUserId, string? ClaimedByUsername, DateTime? ClaimedAt, string? RedeemedByUserId, string? RedeemedByUsername, DateTime? RedeemedAt, string? RedeemedItemKey)> CreateSnapshot()
    {
        lock (_lock)
        {
            return _store.ToDictionary(
                kv => kv.Key,
                kv => (kv.Value.Status, kv.Value.ClaimedByUserId, kv.Value.ClaimedByUsername, kv.Value.ClaimedAt, kv.Value.RedeemedByUserId, kv.Value.RedeemedByUsername, kv.Value.RedeemedAt, kv.Value.RedeemedItemKey));
        }
    }

    internal void RestoreSnapshot(Dictionary<string, (string Status, string? ClaimedByUserId, string? ClaimedByUsername, DateTime? ClaimedAt, string? RedeemedByUserId, string? RedeemedByUsername, DateTime? RedeemedAt, string? RedeemedItemKey)> snapshot)
    {
        lock (_lock)
        {
            foreach (var (id, state) in snapshot)
            {
                if (_store.TryGetValue(id, out var t))
                {
                    t.Status = state.Status;
                    t.ClaimedByUserId = state.ClaimedByUserId;
                    t.ClaimedByUsername = state.ClaimedByUsername;
                    t.ClaimedAt = state.ClaimedAt;
                    t.RedeemedByUserId = state.RedeemedByUserId;
                    t.RedeemedByUsername = state.RedeemedByUsername;
                    t.RedeemedAt = state.RedeemedAt;
                    t.RedeemedItemKey = state.RedeemedItemKey;
                }
            }
        }
    }
}

public class InMemoryFriendshipRepository : IFriendshipRepository
{
    private readonly ConcurrentDictionary<string, Friendship> _store = new();
    private readonly object _lock = new();

    public Task<Friendship?> GetByIdAsync(string id, IClientSessionHandle? session = null)
    {
        if (!ObjectId.TryParse(id, out _)) return Task.FromResult<Friendship?>(null);
        return Task.FromResult(_store.TryGetValue(id, out var f) ? f : null);
    }

    public Task<Friendship?> GetByPairKeyAsync(string userPairKey, IClientSessionHandle? session = null)
    {
        lock (_lock)
        {
            return Task.FromResult(_store.Values.FirstOrDefault(f => string.Equals(f.UserPairKey, userPairKey, StringComparison.Ordinal)));
        }
    }

    public Task<bool> AreFriendsAsync(string userId1, string userId2, IClientSessionHandle? session = null)
    {
        var pairKey = Friendship.BuildPairKey(userId1, userId2);
        lock (_lock)
        {
            return Task.FromResult(_store.Values.Any(f =>
                string.Equals(f.UserPairKey, pairKey, StringComparison.Ordinal) &&
                string.Equals(f.Status, FriendshipStatus.Accepted, StringComparison.Ordinal)));
        }
    }

    public Task<List<Friendship>> GetByUserAndTargetsAsync(string currentUserId, IReadOnlyCollection<string> targetUserIds)
    {
        var pairKeys = targetUserIds
            .Where(id => !string.IsNullOrWhiteSpace(id) && !string.Equals(id, currentUserId, StringComparison.Ordinal))
            .Select(id => Friendship.BuildPairKey(currentUserId, id))
            .ToHashSet(StringComparer.Ordinal);
        lock (_lock)
        {
            return Task.FromResult(_store.Values.Where(f => pairKeys.Contains(f.UserPairKey)).ToList());
        }
    }

    public Task<List<Friendship>> GetAcceptedByUserAsync(string userId)
    {
        lock (_lock)
        {
            return Task.FromResult(_store.Values
                .Where(f =>
                    string.Equals(f.Status, FriendshipStatus.Accepted, StringComparison.Ordinal) &&
                    (string.Equals(f.RequesterId, userId, StringComparison.Ordinal) || string.Equals(f.AddresseeId, userId, StringComparison.Ordinal)))
                .OrderByDescending(f => f.AcceptedAt ?? f.CreatedAt)
                .ToList());
        }
    }

    public Task<List<Friendship>> GetPendingByUserAsync(string userId)
    {
        lock (_lock)
        {
            return Task.FromResult(_store.Values
                .Where(f =>
                    string.Equals(f.Status, FriendshipStatus.Pending, StringComparison.Ordinal) &&
                    (string.Equals(f.RequesterId, userId, StringComparison.Ordinal) || string.Equals(f.AddresseeId, userId, StringComparison.Ordinal)))
                .OrderByDescending(f => f.CreatedAt)
                .ThenByDescending(f => f.Id, StringComparer.Ordinal)
                .ToList());
        }
    }

    public Task<Friendship> CreateAsync(Friendship friendship)
    {
        lock (_lock)
        {
            if (_store.Values.Any(f => string.Equals(f.UserPairKey, friendship.UserPairKey, StringComparison.Ordinal)))
            {
                throw new TheEmptyRoom.Infrastructure.Exceptions.DuplicateFriendshipException(
                    $"Friendship pair '{friendship.UserPairKey}' already exists.");
            }
            friendship.Id ??= ObjectId.GenerateNewId().ToString();
            _store[friendship.Id] = friendship;
            return Task.FromResult(friendship);
        }
    }

    public Task<Friendship?> TryAcceptAsync(string friendshipId, string addresseeId, DateTime acceptedAt)
    {
        if (!ObjectId.TryParse(friendshipId, out _)) return Task.FromResult<Friendship?>(null);
        lock (_lock)
        {
            if (!_store.TryGetValue(friendshipId, out var f)) return Task.FromResult<Friendship?>(null);
            if (!string.Equals(f.AddresseeId, addresseeId, StringComparison.Ordinal) ||
                !string.Equals(f.Status, FriendshipStatus.Pending, StringComparison.Ordinal))
            {
                return Task.FromResult<Friendship?>(null);
            }

            f.Status = FriendshipStatus.Accepted;
            f.AcceptedAt = acceptedAt;
            f.UpdatedAt = acceptedAt;
            return Task.FromResult<Friendship?>(f);
        }
    }

    public Task<Friendship?> TryAutoAcceptByPairKeyAsync(string userPairKey, string expectedRequesterId, DateTime acceptedAt)
    {
        lock (_lock)
        {
            var f = _store.Values.FirstOrDefault(x =>
                string.Equals(x.UserPairKey, userPairKey, StringComparison.Ordinal) &&
                string.Equals(x.RequesterId, expectedRequesterId, StringComparison.Ordinal) &&
                string.Equals(x.Status, FriendshipStatus.Pending, StringComparison.Ordinal));
            if (f is null) return Task.FromResult<Friendship?>(null);

            f.Status = FriendshipStatus.Accepted;
            f.AcceptedAt = acceptedAt;
            f.UpdatedAt = acceptedAt;
            return Task.FromResult<Friendship?>(f);
        }
    }

    public Task<bool> DeleteByIdAsync(string friendshipId)
    {
        if (!ObjectId.TryParse(friendshipId, out _)) return Task.FromResult(false);
        return Task.FromResult(_store.TryRemove(friendshipId, out _));
    }

    public Task<bool> DeleteAcceptedByPairKeyAsync(string userPairKey)
    {
        lock (_lock)
        {
            var match = _store.Values.FirstOrDefault(f =>
                string.Equals(f.UserPairKey, userPairKey, StringComparison.Ordinal) &&
                string.Equals(f.Status, FriendshipStatus.Accepted, StringComparison.Ordinal));
            if (match?.Id is null) return Task.FromResult(false);
            return Task.FromResult(_store.TryRemove(match.Id, out _));
        }
    }
}

public class InMemoryTicketTransferRepository : ITicketTransferRepository
{
    private readonly ConcurrentDictionary<string, TicketTransfer> _store = new();
    private readonly object _lock = new();

    public Task<TicketTransfer> InsertAsync(TicketTransfer transfer, IClientSessionHandle? session = null)
    {
        lock (_lock)
        {
            transfer.Id ??= ObjectId.GenerateNewId().ToString();
            if (transfer.TransferredAt == default) transfer.TransferredAt = DateTime.UtcNow;
            _store[transfer.Id] = transfer;
            return Task.FromResult(transfer);
        }
    }

    public Task<(List<TicketTransfer> Items, long TotalCount)> GetPagedByUserAsync(
        string userId,
        string? type = "all",
        int page = 1,
        int limit = 20)
    {
        var safePage = Math.Max(1, page);
        var safeLimit = Math.Clamp(limit, 1, 50);
        var normalizedType = (type ?? "all").Trim().ToLowerInvariant();
        lock (_lock)
        {
            IEnumerable<TicketTransfer> q = _store.Values;
            q = normalizedType switch
            {
                "sent" => q.Where(t => string.Equals(t.FromUserId, userId, StringComparison.Ordinal)),
                "received" => q.Where(t => string.Equals(t.ToUserId, userId, StringComparison.Ordinal)),
                _ => q.Where(t =>
                    string.Equals(t.FromUserId, userId, StringComparison.Ordinal) ||
                    string.Equals(t.ToUserId, userId, StringComparison.Ordinal))
            };

            var ordered = q.OrderByDescending(t => t.TransferredAt).ThenByDescending(t => t.Id, StringComparer.Ordinal).ToList();
            return Task.FromResult((ordered.Skip((safePage - 1) * safeLimit).Take(safeLimit).ToList(), ordered.LongCount()));
        }
    }
}
