using System.Collections.Concurrent;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MongoDB.Bson;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;
using TheEmptyRoom.Infrastructure.Ultilities;

namespace TheEmptyRoom.Tests;

/// <summary>
/// Isolated in-memory WebApplicationFactory running the full ASP.NET Core HTTP pipeline
/// (Routing, ModelState, JWT Bearer + jti OnTokenValidated, RBAC, CORS, RateLimiter, Compression, IMemoryCache)
/// without mutating production MongoDB, Cloudinary, Brevo, or PayOS.
/// </summary>
public class WebPlatformTestFactory : WebApplicationFactory<Program>
{
    public InMemoryUserRepository Users { get; } = new();
    public InMemoryOtpTokenRepository OtpTokens { get; } = new();
    public InMemoryPaymentRepository Payments { get; } = new();
    public InMemorySkinRepository Skins { get; } = new();
    public InMemoryNewsRepository News { get; } = new();
    public InMemoryFileStorageService FileStorage { get; } = new();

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
        builder.UseSetting("PayOS:ReturnUrl", "https://the-empty-room.onrender.com/store?payment=return");
        builder.UseSetting("PayOS:CancelUrl", "https://the-empty-room.onrender.com/store?payment=cancel");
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
                ["PayOS:ReturnUrl"] = "https://the-empty-room.onrender.com/store?payment=return",
                ["PayOS:CancelUrl"] = "https://the-empty-room.onrender.com/store?payment=cancel",
                ["PayOS:WebhookUrl"] = ""
            });
        });

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IUserRepository>();
            services.RemoveAll<IOtpTokenRepository>();
            services.RemoveAll<IPaymentRepository>();
            services.RemoveAll<ISkinRepository>();
            services.RemoveAll<INewsRepository>();
            services.RemoveAll<IFileStorageService>();
            services.RemoveAll<EmailSender>();

            services.AddSingleton<IUserRepository>(Users);
            services.AddSingleton<IOtpTokenRepository>(OtpTokens);
            services.AddSingleton<IPaymentRepository>(Payments);
            services.AddSingleton<ISkinRepository>(Skins);
            services.AddSingleton<INewsRepository>(News);
            services.AddSingleton<IFileStorageService>(FileStorage);
            services.AddTransient<EmailSender>(sp => new NoOpEmailSender(sp.GetRequiredService<IConfiguration>()));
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

    public Payment SeedPayment(string userId, long orderCode, string itemKey = "soldier", decimal amount = 50000, string status = "pending")
    {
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
            CreatedAt = DateTime.UtcNow
        };
        Payments.Seed(payment);
        return payment;
    }
}

public class NoOpEmailSender : EmailSender
{
    public NoOpEmailSender(IConfiguration config) : base(config) { }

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

    public Task<List<User>> GetAllAsync() => Task.FromResult(_store.Values.ToList());

    public Task<List<User>> GetAllAsync(int page, int pageSize) =>
        Task.FromResult(_store.Values.Skip((page - 1) * pageSize).Take(pageSize).ToList());

    public Task<User?> GetByIdAsync(string id) =>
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
        _store[user.Id] = user;
        return Task.FromResult(user);
    }

    public Task UpdateAsync(User user)
    {
        if (!string.IsNullOrEmpty(user.Id)) _store[user.Id] = user;
        return Task.CompletedTask;
    }

    public Task<bool> TrySetOnlineAsync(string userId, string platform, DateTime lastLogin, string? sessionId = null)
    {
        if (!_store.TryGetValue(userId, out var u)) return Task.FromResult(false);
        lock (u)
        {
            if (platform == LoginPlatform.Game)
            {
                if (u.IsGameOnline) return Task.FromResult(false);
                u.IsGameOnline = true;
                u.GameLastSeenAt = lastLogin;
                u.ActiveGameSessionId = sessionId;
            }
            else
            {
                if (u.IsWebOnline) return Task.FromResult(false);
                u.IsWebOnline = true;
                u.WebLastSeenAt = lastLogin;
                u.ActiveWebSessionId = sessionId;
            }
            u.LastLogin = lastLogin;
            return Task.FromResult(true);
        }
    }

    public Task ForceSetOnlineAsync(string userId, string platform, DateTime lastLogin, string? sessionId = null)
    {
        if (_store.TryGetValue(userId, out var u))
        {
            lock (u)
            {
                if (platform == LoginPlatform.Game)
                {
                    u.IsGameOnline = true;
                    u.GameLastSeenAt = lastLogin;
                    u.ActiveGameSessionId = sessionId;
                }
                else
                {
                    u.IsWebOnline = true;
                    u.WebLastSeenAt = lastLogin;
                    u.ActiveWebSessionId = sessionId;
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
                    if (sessionId == null || u.ActiveGameSessionId == sessionId)
                    {
                        u.IsGameOnline = false;
                        u.ActiveGameSessionId = null;
                    }
                }
                else
                {
                    if (sessionId == null || u.ActiveWebSessionId == sessionId)
                    {
                        u.IsWebOnline = false;
                        u.ActiveWebSessionId = null;
                    }
                }
            }
        }
        return Task.CompletedTask;
    }

    public Task<bool> UpdateHeartbeatAsync(string userId, string platform, string? sessionId, DateTime timestamp)
    {
        if (!_store.TryGetValue(userId, out var u)) return Task.FromResult(false);
        lock (u)
        {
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
        if (!_store.TryGetValue(userId, out var u)) return Task.FromResult(false);
        return Task.FromResult(platform == LoginPlatform.Game
            ? u.IsGameOnline && u.ActiveGameSessionId == sessionId
            : u.IsWebOnline && u.ActiveWebSessionId == sessionId);
    }

    public Task DeleteAsync(string id)
    {
        _store.TryRemove(id, out _);
        return Task.CompletedTask;
    }

    public Task<bool> AddOwnedItemKeyAsync(string userId, string itemKey, decimal spentAmount = 0)
    {
        if (!_store.TryGetValue(userId, out var u)) return Task.FromResult(false);
        u.OwnedItemKeys ??= new List<string>();
        if (!u.OwnedItemKeys.Contains(itemKey, StringComparer.OrdinalIgnoreCase))
        {
            u.OwnedItemKeys.Add(itemKey);
            u.TotalSpent += spentAmount;
            u.OrderCount++;
            return Task.FromResult(true);
        }
        return Task.FromResult(false);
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
        var list = q.ToList();
        return Task.FromResult((list.Skip((page - 1) * limit).Take(limit).ToList(), (long)list.Count));
    }

    public Task<long> GetTotalUsersCountAsync() => Task.FromResult((long)_store.Count);
    public Task<long> GetPayingUsersCountAsync() => Task.FromResult((long)_store.Values.Count(u => u.TotalSpent > 0));
    public Task<List<User>> GetRecentUsersAsync(int limit) => Task.FromResult(_store.Values.OrderByDescending(u => u.CreatedAt).Take(limit).ToList());
}

public class InMemoryOtpTokenRepository : IOtpTokenRepository
{
    private readonly ConcurrentDictionary<string, OtpToken> _store = new();
    private static string Key(string userId, string purpose) => $"{userId}:{purpose}";

    public Task<OtpToken?> GetAsync(string userId, string purpose) =>
        Task.FromResult(_store.TryGetValue(Key(userId, purpose), out var t) ? t : null);

    public Task UpsertAsync(OtpToken token)
    {
        _store[Key(token.UserId, token.Purpose)] = token;
        return Task.CompletedTask;
    }

    public Task IncrementAttemptsAsync(string userId, string purpose)
    {
        if (_store.TryGetValue(Key(userId, purpose), out var t)) t.Attempts++;
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string userId, string purpose)
    {
        _store.TryRemove(Key(userId, purpose), out _);
        return Task.CompletedTask;
    }

    public Task DeleteByUserIdAsync(string userId)
    {
        foreach (var k in _store.Keys.Where(k => k.StartsWith(userId + ":")).ToList())
            _store.TryRemove(k, out _);
        return Task.CompletedTask;
    }
}

public class InMemoryPaymentRepository : IPaymentRepository
{
    private readonly ConcurrentDictionary<long, Payment> _store = new();

    public void Seed(Payment payment)
    {
        payment.Id ??= ObjectId.GenerateNewId().ToString();
        _store[payment.OrderCode] = payment;
    }

    public Task<Payment> CreateAsync(Payment payment)
    {
        payment.Id ??= ObjectId.GenerateNewId().ToString();
        _store[payment.OrderCode] = payment;
        return Task.FromResult(payment);
    }

    public Task<Payment?> GetByIdAsync(string id) =>
        Task.FromResult(_store.Values.FirstOrDefault(p => p.Id == id));

    public Task<Payment?> GetByOrderCodeAsync(long orderCode) =>
        Task.FromResult(_store.TryGetValue(orderCode, out var p) ? p : null);

    public Task<Payment?> GetByOrderCodeForUserAsync(long orderCode, string userId) =>
        Task.FromResult(_store.TryGetValue(orderCode, out var p) && p.UserId == userId ? p : null);

    public Task<List<Payment>> GetByUserIdAsync(string userId) =>
        Task.FromResult(_store.Values.Where(p => p.UserId == userId).ToList());

    public Task<bool> MarkPaidAsync(long orderCode, string? reference)
    {
        if (!_store.TryGetValue(orderCode, out var p) || PaymentStatus.IsSuccess(p.Status)) return Task.FromResult(false);
        p.Status = PaymentStatus.Paid;
        p.TransactionRef = reference;
        p.PaidAt = DateTime.UtcNow;
        return Task.FromResult(true);
    }

    public Task<bool> UpdateCheckoutDetailsAsync(long orderCode, string checkoutUrl, string? paymentLinkId, string? qrCode = null)
    {
        if (!_store.TryGetValue(orderCode, out var p)) return Task.FromResult(false);
        p.CheckoutUrl = checkoutUrl;
        p.PaymentLinkId = paymentLinkId;
        p.QrCode = qrCode;
        return Task.FromResult(true);
    }

    public Task<bool> UpdateStatusAsync(long orderCode, string status)
    {
        if (!_store.TryGetValue(orderCode, out var p)) return Task.FromResult(false);
        p.Status = status;
        return Task.FromResult(true);
    }

    public Task<bool> CancelOrderAsync(string idOrOrderCode, string? note = null)
    {
        var payment = _store.Values.FirstOrDefault(p => p.Id == idOrOrderCode || p.OrderCode.ToString() == idOrOrderCode);
        if (payment == null || !PaymentStatus.IsPending(payment.Status)) return Task.FromResult(false);
        payment.Status = PaymentStatus.Cancelled;
        payment.Note = note;
        return Task.FromResult(true);
    }

    public Task<(List<Payment> Items, long TotalCount)> GetOrdersAsync(int page, int limit, string? search = null, string? status = null)
    {
        IEnumerable<Payment> q = _store.Values;
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(p => string.Equals(p.Status, status, StringComparison.OrdinalIgnoreCase));
        var list = q.ToList();
        return Task.FromResult((list.Skip((page - 1) * limit).Take(limit).ToList(), (long)list.Count));
    }

    public Task<List<Payment>> GetRecentPaymentsAsync(int limit) =>
        Task.FromResult(_store.Values.OrderByDescending(p => p.CreatedAt).Take(limit).ToList());

    public Task<List<Payment>> GetAllPaymentsAsync() => Task.FromResult(_store.Values.ToList());
}

public class InMemorySkinRepository : ISkinRepository
{
    private readonly ConcurrentDictionary<string, Skin> _store = new();
    public int GetActiveCallCount { get; private set; }

    public void Seed(Skin skin)
    {
        skin.Id ??= ObjectId.GenerateNewId().ToString();
        _store[skin.Id] = skin;
    }

    public Task<List<Skin>> GetAllAsync() => Task.FromResult(_store.Values.ToList());

    public Task<List<Skin>> GetActiveAsync()
    {
        GetActiveCallCount++;
        return Task.FromResult(_store.Values.Where(s => string.Equals(s.Status, "active", StringComparison.OrdinalIgnoreCase)).ToList());
    }

    public Task<Skin?> GetByIdAsync(string id) =>
        Task.FromResult(_store.TryGetValue(id, out var s) ? s : null);

    public Task<Skin?> GetByKeyAsync(string itemKey) =>
        Task.FromResult(_store.Values.FirstOrDefault(s => string.Equals(s.ItemKey, itemKey, StringComparison.OrdinalIgnoreCase)));

    public Task<Skin> CreateAsync(Skin skin)
    {
        skin.Id ??= ObjectId.GenerateNewId().ToString();
        _store[skin.Id] = skin;
        return Task.FromResult(skin);
    }

    public Task UpdateAsync(Skin skin)
    {
        if (!string.IsNullOrEmpty(skin.Id)) _store[skin.Id] = skin;
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string id)
    {
        _store.TryRemove(id, out _);
        return Task.CompletedTask;
    }

    public Task IncrementSalesAsync(string itemKey, decimal amount)
    {
        var s = _store.Values.FirstOrDefault(x => string.Equals(x.ItemKey, itemKey, StringComparison.OrdinalIgnoreCase));
        if (s != null) { s.SalesCount++; s.Revenue += amount; }
        return Task.CompletedTask;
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
        return Task.FromResult(q.OrderByDescending(n => n.Pinned).ThenByDescending(n => n.CreatedAt).ToList());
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
        IEnumerable<NewsPost> q = _store.Values;
        if (!string.IsNullOrWhiteSpace(category) && !string.Equals(category, "all", StringComparison.OrdinalIgnoreCase))
            q = q.Where(n => string.Equals(n.Category, category, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(status) && !string.Equals(status, "all", StringComparison.OrdinalIgnoreCase))
            q = q.Where(n => string.Equals(n.Status, status, StringComparison.OrdinalIgnoreCase));
        return Task.FromResult(q.OrderByDescending(n => n.Pinned).ThenByDescending(n => n.CreatedAt).ToList());
    }

    public Task<NewsPost> CreateAsync(NewsPost newsPost)
    {
        newsPost.Id ??= ObjectId.GenerateNewId().ToString();
        _store[newsPost.Id] = newsPost;
        return Task.FromResult(newsPost);
    }

    public Task<bool> UpdateAsync(NewsPost newsPost)
    {
        if (string.IsNullOrEmpty(newsPost.Id) || !_store.ContainsKey(newsPost.Id)) return Task.FromResult(false);
        _store[newsPost.Id] = newsPost;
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
