using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using PayOS;
using TheEmptyRoom.CoreAPI.DTOs.Requests;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Models;
using TheEmptyRoom.Infrastructure.Services;
using Xunit;

namespace TheEmptyRoom.Tests;

public class SkinVerifyAndCheckoutGuardTests
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    private static async Task<string> LoginAndGetTokenAsync(HttpClient client, string username, string password)
    {
        var resp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            UsernameOrEmail = username,
            Password = password,
            Platform = "web"
        });
        resp.EnsureSuccessStatusCode();
        var body = await resp.Content.ReadFromJsonAsync<ApiResponse<AuthResponse>>(JsonOpts);
        return body!.Data!.Token!;
    }

    private static HttpRequestMessage Authorized(HttpMethod method, string url, string token, object? body = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) req.Content = JsonContent.Create(body);
        return req;
    }

    [Fact]
    public async Task VerifySkinForCheckout_ReturnsCanPurchaseTrue_WhenSkinUnchanged_AndIncludesUpdatedAtInSkinResponses()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("buyer_v1", "bv1@ter.com", "Password123!");
        var skin = factory.SeedSkin("soldier", "Soldier", price: 50000, status: "active");
        var client = factory.CreateClient();
        var token = await LoginAndGetTokenAsync(client, "buyer_v1", "Password123!");

        // Verify GET /api/store/skins and GET /api/store/skins/{itemKey} expose Version & UpdatedAt
        var listResp = await client.GetFromJsonAsync<ApiResponse<List<PublicSkinResponse>>>("/api/store/skins", JsonOpts);
        var listedSkin = Assert.Single(listResp!.Data!, s => s.ItemKey == "soldier");
        Assert.NotNull(listedSkin.UpdatedAt);
        Assert.Equal(1L, listedSkin.Version);

        var detailResp = await client.GetFromJsonAsync<ApiResponse<PublicSkinResponse>>("/api/store/skins/soldier", JsonOpts);
        Assert.NotNull(detailResp!.Data!.UpdatedAt);
        Assert.Equal(1L, detailResp.Data.Version);

        // Verify with matching Price and atomic Version
        var verifyHttp = await client.SendAsync(Authorized(
            HttpMethod.Post,
            "/api/store/skins/soldier/verify",
            token,
            new VerifySkinForCheckoutRequest
            {
                ExpectedPrice = skin.Price,
                ExpectedVersion = listedSkin.Version
            }));

        Assert.Equal(HttpStatusCode.OK, verifyHttp.StatusCode);
        var verifyBody = await verifyHttp.Content.ReadFromJsonAsync<ApiResponse<VerifySkinForCheckoutResponse>>(JsonOpts);
        Assert.True(verifyBody!.Success);
        Assert.True(verifyBody.Data!.CanPurchase);
        Assert.Equal("Skin is valid for checkout.", verifyBody.Data.Message);
    }

    [Fact]
    public async Task VerifySkinForCheckout_ReturnsCanPurchaseFalse_WhenHiddenDeletedOwnedOrModified()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("admin_v2", "av2@ter.com", "AdminPass123!", role: "admin");
        factory.SeedUser("buyer_v2", "bv2@ter.com", "Password123!", ownedItems: new List<string> { "kane", "owned_skin" });

        var activeSkin = factory.SeedSkin("vanguard", "Vanguard", price: 60000, status: "active");
        var hiddenSkin = factory.SeedSkin("hidden_one", "Hidden One", price: 60000, status: "hidden");
        var ownedSkin = factory.SeedSkin("owned_skin", "Owned Skin", price: 60000, status: "active");

        var client = factory.CreateClient();
        var buyerToken = await LoginAndGetTokenAsync(client, "buyer_v2", "Password123!");

        // 1. Deleted / missing skin
        var deletedRes = await client.PostAsJsonAsync("/api/store/skins/non_existent/verify", new VerifySkinForCheckoutRequest());
        var deletedBody = await deletedRes.Content.ReadFromJsonAsync<ApiResponse<VerifySkinForCheckoutResponse>>(JsonOpts);
        Assert.Equal(HttpStatusCode.OK, deletedRes.StatusCode);
        Assert.False(deletedBody!.Data!.CanPurchase);
        Assert.Equal(Skin.ChangedOrUnavailableMessage, deletedBody.Data.Message);

        // 2. Hidden skin
        var hiddenRes = await client.PostAsJsonAsync($"/api/store/skins/{hiddenSkin.ItemKey}/verify", new VerifySkinForCheckoutRequest());
        var hiddenBody = await hiddenRes.Content.ReadFromJsonAsync<ApiResponse<VerifySkinForCheckoutResponse>>(JsonOpts);
        Assert.False(hiddenBody!.Data!.CanPurchase);
        Assert.Equal(Skin.ChangedOrUnavailableMessage, hiddenBody.Data.Message);

        // 3. Already owned skin (authenticated user)
        var ownedHttp = await client.SendAsync(Authorized(
            HttpMethod.Post,
            $"/api/store/skins/{ownedSkin.ItemKey}/verify",
            buyerToken,
            new VerifySkinForCheckoutRequest { ExpectedPrice = 60000, ExpectedUpdatedAt = ownedSkin.UpdatedAt }));
        var ownedBody = await ownedHttp.Content.ReadFromJsonAsync<ApiResponse<VerifySkinForCheckoutResponse>>(JsonOpts);
        Assert.False(ownedBody!.Data!.CanPurchase);
        Assert.Equal(Skin.ChangedOrUnavailableMessage, ownedBody.Data.Message);

        // 4. Price mismatch
        var priceChangedRes = await client.PostAsJsonAsync(
            $"/api/store/skins/{activeSkin.ItemKey}/verify",
            new VerifySkinForCheckoutRequest { ExpectedPrice = 50000, ExpectedUpdatedAt = activeSkin.UpdatedAt });
        var priceChangedBody = await priceChangedRes.Content.ReadFromJsonAsync<ApiResponse<VerifySkinForCheckoutResponse>>(JsonOpts);
        Assert.False(priceChangedBody!.Data!.CanPurchase);
        Assert.Equal(Skin.ChangedOrUnavailableMessage, priceChangedBody.Data.Message);

        // 5. UpdatedAt mismatch (> 1 second — e.g. admin edited title/description/image)
        var updatedAtRes = await client.PostAsJsonAsync(
            $"/api/store/skins/{activeSkin.ItemKey}/verify",
            new VerifySkinForCheckoutRequest
            {
                ExpectedPrice = activeSkin.Price,
                ExpectedUpdatedAt = activeSkin.UpdatedAt!.Value.AddSeconds(-10)
            });
        var updatedAtBody = await updatedAtRes.Content.ReadFromJsonAsync<ApiResponse<VerifySkinForCheckoutResponse>>(JsonOpts);
        Assert.False(updatedAtBody!.Data!.CanPurchase);
        Assert.Equal(Skin.ChangedOrUnavailableMessage, updatedAtBody.Data.Message);

        // 6. Another user purchasing the same skin (IncrementSalesAsync) must NOT change Version/UpdatedAt or invalidate verify!
        await factory.Skins.IncrementSalesAsync(activeSkin.ItemKey, activeSkin.Price);
        var afterOtherSaleRes = await client.PostAsJsonAsync(
            $"/api/store/skins/{activeSkin.ItemKey}/verify",
            new VerifySkinForCheckoutRequest
            {
                ExpectedPrice = activeSkin.Price,
                ExpectedVersion = activeSkin.Version
            });
        var afterOtherSaleBody = await afterOtherSaleRes.Content.ReadFromJsonAsync<ApiResponse<VerifySkinForCheckoutResponse>>(JsonOpts);
        Assert.True(afterOtherSaleBody!.Data!.CanPurchase);
    }

    [Fact]
    public async Task CreateCheckout_Returns409AndCreatesZeroOrders_WhenAmountOrUpdatedAtMismatchesDb()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("buyer_v3", "bv3@ter.com", "Password123!");
        var skin = factory.SeedSkin("the_boss", "The Boss", price: 99000, status: "active");
        var client = factory.CreateClient();
        var buyerToken = await LoginAndGetTokenAsync(client, "buyer_v3", "Password123!");

        // Mismatched Amount -> 409 Conflict, no Payment created
        var wrongPriceHttp = await client.SendAsync(Authorized(
            HttpMethod.Post,
            "/api/payment/payos/create-link",
            buyerToken,
            new CreateCheckoutRequest
            {
                ItemKey = "the_boss",
                Amount = 50000,
                ExpectedUpdatedAt = skin.UpdatedAt
            }));
        Assert.Equal(HttpStatusCode.Conflict, wrongPriceHttp.StatusCode);
        var wrongPriceBody = await wrongPriceHttp.Content.ReadFromJsonAsync<ApiResponse<object>>(JsonOpts);
        Assert.Equal(Skin.ChangedOrUnavailableMessage, wrongPriceBody!.Message);
        Assert.Empty(await factory.Payments.GetAllPaymentsAsync());

        // Mismatched ExpectedUpdatedAt -> 409 Conflict, no Payment created
        var staleTimestampHttp = await client.SendAsync(Authorized(
            HttpMethod.Post,
            "/api/payments/checkout",
            buyerToken,
            new CreateCheckoutRequest
            {
                ItemKey = "the_boss",
                Amount = 99000,
                ExpectedUpdatedAt = skin.UpdatedAt!.Value.AddSeconds(-5)
            }));
        Assert.Equal(HttpStatusCode.Conflict, staleTimestampHttp.StatusCode);
        var staleBody = await staleTimestampHttp.Content.ReadFromJsonAsync<ApiResponse<object>>(JsonOpts);
        Assert.Equal(Skin.ChangedOrUnavailableMessage, staleBody!.Message);
        Assert.Empty(await factory.Payments.GetAllPaymentsAsync());
    }

    [Fact]
    public async Task CreateCheckout_LegacyClientWithoutAmountOrUpdatedAt_PassesValidationAndUsesDbPrice()
    {
        var paymentRepo = new InMemoryPaymentRepository();
        var userRepo = new InMemoryUserRepository();
        var skinRepo = new InMemorySkinRepository();
        var txRunner = new InMemoryMongoTransactionRunner(paymentRepo, userRepo, skinRepo);

        var user = new User
        {
            Id = ObjectId.GenerateNewId().ToString(),
            Username = "legacy_buyer",
            Email = "legacy@ter.com",
            OwnedItemKeys = new List<string> { "kane" }
        };
        userRepo.Seed(user);

        var skin = new Skin
        {
            Id = ObjectId.GenerateNewId().ToString(),
            ItemKey = "scientist",
            Name = "Scientist",
            Price = 85000,
            Status = "active",
            CreatedAt = DateTime.UtcNow.AddDays(-1),
            UpdatedAt = DateTime.UtcNow.AddHours(-1)
        };
        skinRepo.Seed(skin);

        var client = new PayOSClient(new PayOSOptions { ClientId = "test-cid", ApiKey = "test-akey", ChecksumKey = "test-ckey" });
        var service = new PayOSPaymentService(
            client,
            Options.Create(new PayOSSettings { ClientId = "test-cid", ApiKey = "test-akey", ChecksumKey = "test-ckey" }),
            paymentRepo,
            skinRepo,
            userRepo,
            NullLogger<PayOSPaymentService>.Instance,
            txRunner);

        // Legacy call omits expectedAmount & expectedUpdatedAt:
        // Should pass Snapshot Transaction validation, insert Payment with DB price 85000,
        // then fail at dummy PayOS credentials and compensate pending -> failed.
        await Assert.ThrowsAnyAsync<Exception>(() => service.CreateAsync(user.Id!, "scientist"));

        Assert.Equal(1, txRunner.ExecutionCount);
        Assert.Equal(0, txRunner.RollbackCount);

        var createdOrder = Assert.Single(await paymentRepo.GetAllPaymentsAsync());
        Assert.Equal(85000, createdOrder.Amount);
        Assert.Equal(PaymentStatus.Failed, createdOrder.Status);
        Assert.NotNull(createdOrder.ExpiryTime);
        Assert.Equal(Payment.PendingDuration, createdOrder.ExpiryTime - createdOrder.CreatedAt);
    }

    [Fact]
    public async Task AdminStoreGetSkins_ReturnsActiveAndHiddenForAdmin_FiltersHidden_AndBlocksNonAdmin()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("admin_skins", "askins@ter.com", "AdminPass123!", role: "admin");
        factory.SeedUser("normal_user", "nuser@ter.com", "Password123!", role: "user");

        factory.SeedSkin("soldier", "Soldier", price: 50000, status: "active");
        factory.SeedSkin("student", "College Student", price: 20000, status: "hidden");

        var client = factory.CreateClient();
        var adminToken = await LoginAndGetTokenAsync(client, "admin_skins", "AdminPass123!");
        var userToken = await LoginAndGetTokenAsync(client, "normal_user", "Password123!");

        // 1. Unauthenticated -> 401 Unauthorized
        var unauthRes = await client.GetAsync("/api/admin/store/skins");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthRes.StatusCode);

        // 2. Normal user -> 403 Forbidden
        var userRes = await client.SendAsync(Authorized(HttpMethod.Get, "/api/admin/store/skins", userToken));
        Assert.Equal(HttpStatusCode.Forbidden, userRes.StatusCode);

        // 3. Admin gets both active and hidden skins
        var adminAllRes = await client.SendAsync(Authorized(HttpMethod.Get, "/api/admin/store/skins", adminToken));
        Assert.Equal(HttpStatusCode.OK, adminAllRes.StatusCode);
        var adminAllBody = await adminAllRes.Content.ReadFromJsonAsync<ApiResponse<List<SkinResponse>>>(JsonOpts);
        Assert.Equal(2, adminAllBody!.Data!.Count);
        Assert.Contains(adminAllBody.Data, s => s.ItemKey == "soldier" && s.Status == "active");
        Assert.Contains(adminAllBody.Data, s => s.ItemKey == "student" && s.Status == "hidden");

        // 4. Admin filters ?status=hidden -> only hidden skins returned
        var adminHiddenRes = await client.SendAsync(Authorized(HttpMethod.Get, "/api/admin/store/skins?status=hidden", adminToken));
        Assert.Equal(HttpStatusCode.OK, adminHiddenRes.StatusCode);
        var adminHiddenBody = await adminHiddenRes.Content.ReadFromJsonAsync<ApiResponse<List<SkinResponse>>>(JsonOpts);
        var onlyHidden = Assert.Single(adminHiddenBody!.Data!);
        Assert.Equal("student", onlyHidden.ItemKey);
        Assert.Equal("hidden", onlyHidden.Status);
    }
}
