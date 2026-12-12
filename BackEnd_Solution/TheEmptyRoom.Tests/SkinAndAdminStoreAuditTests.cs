using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using MongoDB.Bson;
using TheEmptyRoom.CoreAPI.DTOs.Requests;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;
using Xunit;

namespace TheEmptyRoom.Tests;

/// <summary>
/// Regression tests verifying all 9 Security, Atomic DB, OCC Version, and Performance improvements
/// across SkinsController, AdminStoreController, SkinRepository, and PaymentRepository.
/// </summary>
public class SkinAndAdminStoreAuditTests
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

    // [Item 1] CreateSkinRequest rejects Price < 2000, Price > 100M, and invalid Status
    [Fact]
    public async Task Item1_CreateSkin_ValidatesPriceRangeAndStatusStrictly()
    {
        // DataAnnotation validation checks
        var zeroPrice = new CreateSkinRequest
        {
            ItemKey = "zero_skin",
            Name = "Zero",
            Price = 0,
            Description = "Invalid price",
            ImageUrls = new List<string> { "/a.png" },
            Status = "active"
        };
        var resultsZero = new List<ValidationResult>();
        Assert.False(Validator.TryValidateObject(zeroPrice, new ValidationContext(zeroPrice), resultsZero, validateAllProperties: true));

        var badStatus = new CreateSkinRequest
        {
            ItemKey = "bad_status",
            Name = "Bad",
            Price = 50000,
            Description = "Invalid status",
            ImageUrls = new List<string> { "/a.png" },
            Status = "archived"
        };
        var resultsStatus = new List<ValidationResult>();
        Assert.False(Validator.TryValidateObject(badStatus, new ValidationContext(badStatus), resultsStatus, validateAllProperties: true));

        // End-to-end HTTP checks
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("admin_s1", "as1@ter.com", "AdminPass123!", role: "admin");
        var client = factory.CreateClient();
        var adminToken = await LoginAndGetTokenAsync(client, "admin_s1", "AdminPass123!");

        var resZero = await client.SendAsync(Authorized(HttpMethod.Post, "/api/admin/store/skins", adminToken, zeroPrice));
        Assert.Equal(HttpStatusCode.BadRequest, resZero.StatusCode);

        var resOverflow = await client.SendAsync(Authorized(HttpMethod.Post, "/api/admin/store/skins", adminToken, new CreateSkinRequest
        {
            ItemKey = "huge_skin",
            Name = "Huge",
            Price = 500_000_000m,
            Description = "Too expensive",
            ImageUrls = new List<string> { "/a.png" },
            Status = "active"
        }));
        Assert.Equal(HttpStatusCode.BadRequest, resOverflow.StatusCode);

        var resBadStatus = await client.SendAsync(Authorized(HttpMethod.Post, "/api/admin/store/skins", adminToken, badStatus));
        Assert.Equal(HttpStatusCode.BadRequest, resBadStatus.StatusCode);

        var resValid = await client.SendAsync(Authorized(HttpMethod.Post, "/api/admin/store/skins", adminToken, new CreateSkinRequest
        {
            ItemKey = "valid_skin",
            Name = "Valid Skin",
            Price = 2000m,
            Description = "Min valid PayOS price",
            ImageUrls = new List<string> { "/a.png" },
            Status = "hidden",
            SortOrder = 5
        }));
        Assert.Equal(HttpStatusCode.Created, resValid.StatusCode);
        var created = await resValid.Content.ReadFromJsonAsync<ApiResponse<SkinResponse>>(JsonOpts);
        Assert.Equal(1L, created!.Data!.Version);
        Assert.Equal(5, created.Data.SortOrder);
    }

    // [Item 2] UpdateSkinRequest validation + Atomic UpdateCatalogFieldsAsync preserves SalesCount/Revenue & bumps Version
    [Fact]
    public async Task Item2_UpdateSkin_IsAtomic_PreservesSalesMetrics_AndValidatesPriceAndStatus()
    {
        // Compile-time / reflection guarantee: ISkinRepository must NOT expose ReplaceOne-based UpdateAsync(Skin)
        Assert.Null(typeof(ISkinRepository).GetMethod("UpdateAsync"));

        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("admin_s2", "as2@ter.com", "AdminPass123!", role: "admin");
        var skin = factory.SeedSkin("tactical", "Tactical", price: 50000m, status: "active");
        skin.SalesCount = 5;
        skin.Revenue = 250000m;

        var client = factory.CreateClient();
        var adminToken = await LoginAndGetTokenAsync(client, "admin_s2", "AdminPass123!");

        // Reject negative / overflow price and invalid status
        var negPrice = await client.SendAsync(Authorized(HttpMethod.Put, $"/api/admin/store/skins/{skin.Id}", adminToken, new UpdateSkinRequest { Price = -100m }));
        Assert.Equal(HttpStatusCode.BadRequest, negPrice.StatusCode);

        var hugePrice = await client.SendAsync(Authorized(HttpMethod.Put, $"/api/admin/store/skins/{skin.Id}", adminToken, new UpdateSkinRequest { Price = 3_000_000_000m }));
        Assert.Equal(HttpStatusCode.BadRequest, hugePrice.StatusCode);

        var badStatus = await client.SendAsync(Authorized(HttpMethod.Put, $"/api/admin/store/skins/{skin.Id}", adminToken, new UpdateSkinRequest { Status = "deleted" }));
        Assert.Equal(HttpStatusCode.BadRequest, badStatus.StatusCode);

        // Concurrent Admin update + PayOS IncrementSalesAsync must NOT lose sales or revenue
        var updateTask = client.SendAsync(Authorized(HttpMethod.Put, $"/api/admin/store/skins/{skin.Id}", adminToken, new UpdateSkinRequest
        {
            Name = "Tactical Mk.II",
            Price = 75000m,
            SortOrder = 2
        }));
        var saleTask = factory.Skins.IncrementSalesAsync("tactical", 50000m);

        await Task.WhenAll(updateTask, saleTask);
        var updateResp = await updateTask;
        Assert.Equal(HttpStatusCode.OK, updateResp.StatusCode);

        var stored = await factory.Skins.GetByIdAsync(skin.Id!);
        Assert.Equal("Tactical Mk.II", stored!.Name);
        Assert.Equal(75000m, stored.Price);
        Assert.Equal(2, stored.SortOrder);
        Assert.Equal(2L, stored.Version);
        Assert.Equal(6, stored.SalesCount);
        Assert.Equal(300000m, stored.Revenue);
    }

    // [Item 3] ToggleSkinStatus validates status strictly, bumps Version atomically, and invalidates active skins cache
    [Fact]
    public async Task Item3_ToggleSkinStatus_RejectsInvalidStatus_BumpsVersion_AndInvalidatesCache()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("admin_s3", "as3@ter.com", "AdminPass123!", role: "admin");
        var skin = factory.SeedSkin("ranger", "Ranger", price: 45000m, status: "active");
        var client = factory.CreateClient();
        var adminToken = await LoginAndGetTokenAsync(client, "admin_s3", "AdminPass123!");

        // Prime public cache
        var before = await client.GetFromJsonAsync<ApiResponse<List<PublicSkinResponse>>>("/api/store/skins", JsonOpts);
        Assert.Contains(before!.Data!, s => s.ItemKey == "ranger");
        var callsBefore = factory.Skins.GetActiveCallCount;

        // Invalid status -> 400 BadRequest
        var badRes = await client.SendAsync(Authorized(HttpMethod.Patch, $"/api/admin/store/skins/{skin.Id}/status", adminToken, new SkinStatusRequest { Status = "removed" }));
        Assert.Equal(HttpStatusCode.BadRequest, badRes.StatusCode);

        // Valid status -> 200 OK, Version 1 -> 2, cache invalidated
        var okRes = await client.SendAsync(Authorized(HttpMethod.Patch, $"/api/admin/store/skins/{skin.Id}/status", adminToken, new SkinStatusRequest { Status = "hidden" }));
        Assert.Equal(HttpStatusCode.OK, okRes.StatusCode);
        var okBody = await okRes.Content.ReadFromJsonAsync<ApiResponse<SkinResponse>>(JsonOpts);
        Assert.Equal("hidden", okBody!.Data!.Status);
        Assert.Equal(2L, okBody.Data.Version);

        var after = await client.GetFromJsonAsync<ApiResponse<List<PublicSkinResponse>>>("/api/store/skins", JsonOpts);
        Assert.DoesNotContain(after!.Data!, s => s.ItemKey == "ranger");
        Assert.True(factory.Skins.GetActiveCallCount > callsBefore);
    }

    // [Item 4] DeleteSkin uses skin.Id! (even when called by itemKey), protects "kane" (400) and sold skins (409)
    [Fact]
    public async Task Item4_DeleteSkin_ProtectsDefaultAndSoldSkins_AndDeletesByResolvedObjectId()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("admin_s4", "as4@ter.com", "AdminPass123!", role: "admin");
        factory.SeedSkin("kane", "Kane", price: 2000m, status: "active");
        var soldSkin = factory.SeedSkin("gold_suit", "Gold Suit", price: 99000m, status: "active");
        soldSkin.SalesCount = 2;
        soldSkin.Revenue = 198000m;
        var unsoldSkin = factory.SeedSkin("temp_skin", "Temp Skin", price: 30000m, status: "active");

        var client = factory.CreateClient();
        var adminToken = await LoginAndGetTokenAsync(client, "admin_s4", "AdminPass123!");

        // 1. Protect default skin "kane" -> 400 BadRequest with SKIN_DEFAULT_PROTECTED
        var delKane = await client.SendAsync(Authorized(HttpMethod.Delete, "/api/admin/store/skins/kane", adminToken));
        Assert.Equal(HttpStatusCode.BadRequest, delKane.StatusCode);
        var delKaneBody = await delKane.Content.ReadFromJsonAsync<ApiResponse<object>>(JsonOpts);
        Assert.Equal(AuthErrorCodes.SkinDefaultProtected, delKaneBody!.ErrorCode);
        Assert.NotNull(await factory.Skins.GetByKeyAsync("kane"));

        // 2. Protect skin with SalesCount > 0 -> 409 Conflict with SKIN_HAS_SALES
        var delSold = await client.SendAsync(Authorized(HttpMethod.Delete, $"/api/admin/store/skins/{soldSkin.Id}", adminToken));
        Assert.Equal(HttpStatusCode.Conflict, delSold.StatusCode);
        var delSoldBody = await delSold.Content.ReadFromJsonAsync<ApiResponse<object>>(JsonOpts);
        Assert.Equal(AuthErrorCodes.SkinHasSales, delSoldBody!.ErrorCode);
        Assert.NotNull(await factory.Skins.GetByIdAsync(soldSkin.Id!));

        // 3. Delete unsold skin by passing ItemKey (must resolve skin.Id! and delete properly)
        var delUnsold = await client.SendAsync(Authorized(HttpMethod.Delete, "/api/admin/store/skins/temp_skin", adminToken));
        Assert.Equal(HttpStatusCode.OK, delUnsold.StatusCode);
        Assert.Null(await factory.Skins.GetByIdAsync(unsoldSkin.Id!));
        var auditLogs = await factory.AdminAuditLogs.GetRecentAsync();
        Assert.Contains(auditLogs, l => l.Action == AdminAuditActions.DeleteSkin && l.TargetUserId == unsoldSkin.Id);
    }

    // [Item 5 & 6] Public API omits SalesCount & Revenue, sorts deterministically, and hides hidden skins from guest/non-owner
    [Fact]
    public async Task Item5And6_PublicSkinsApi_HidesCommercialMetrics_SortsDeterministically_AndProtectsHiddenSkins()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("admin_s5", "as5@ter.com", "AdminPass123!", role: "admin");
        factory.SeedUser("owner_u", "owner@ter.com", "Password123!", ownedItems: new List<string> { "kane", "secret_vip" });
        factory.SeedUser("other_u", "other@ter.com", "Password123!", ownedItems: new List<string> { "kane" });

        var sameTime = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var sLowOrder = factory.SeedSkin("alpha", "Alpha", price: 50000m, status: "active");
        sLowOrder.SortOrder = 1;
        sLowOrder.CreatedAt = sameTime;
        sLowOrder.SalesCount = 42;
        sLowOrder.Revenue = 2_100_000m;

        var sTopOrder = factory.SeedSkin("beta", "Beta", price: 60000m, status: "active");
        sTopOrder.SortOrder = 0;
        sTopOrder.CreatedAt = sameTime.AddMinutes(-10);

        var hiddenSkin = factory.SeedSkin("secret_vip", "Secret VIP", price: 150000m, status: "hidden");
        hiddenSkin.SalesCount = 9;
        hiddenSkin.Revenue = 1_350_000m;

        var client = factory.CreateClient();
        var adminToken = await LoginAndGetTokenAsync(client, "admin_s5", "AdminPass123!");
        var ownerToken = await LoginAndGetTokenAsync(client, "owner_u", "Password123!");
        var otherToken = await LoginAndGetTokenAsync(client, "other_u", "Password123!");

        // 1. Public list: sorted by SortOrder ASC (beta=0 before alpha=1), NO salesCount/revenue in raw JSON
        var listRaw = await client.GetStringAsync("/api/store/skins");
        using (var doc = JsonDocument.Parse(listRaw))
        {
            var arr = doc.RootElement.GetProperty("data");
            Assert.Equal(2, arr.GetArrayLength());
            Assert.Equal("beta", arr[0].GetProperty("itemKey").GetString());
            Assert.Equal("alpha", arr[1].GetProperty("itemKey").GetString());
            Assert.False(arr[1].TryGetProperty("salesCount", out _));
            Assert.False(arr[1].TryGetProperty("revenue", out _));
        }

        // 2. Hidden skin detail: 404 for guest & non-owning user
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/store/skins/secret_vip")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(Authorized(HttpMethod.Get, "/api/store/skins/secret_vip", otherToken))).StatusCode);

        // 3. Hidden skin detail: 200 OK for owner & Admin, still omitting salesCount/revenue on public route
        var ownerRes = await client.SendAsync(Authorized(HttpMethod.Get, "/api/store/skins/secret_vip", ownerToken));
        Assert.Equal(HttpStatusCode.OK, ownerRes.StatusCode);
        using (var doc = JsonDocument.Parse(await ownerRes.Content.ReadAsStringAsync()))
        {
            var data = doc.RootElement.GetProperty("data");
            Assert.True(data.GetProperty("owned").GetBoolean());
            Assert.False(data.TryGetProperty("salesCount", out _));
            Assert.False(data.TryGetProperty("revenue", out _));
        }

        var adminRes = await client.SendAsync(Authorized(HttpMethod.Get, "/api/store/skins/secret_vip", adminToken));
        Assert.Equal(HttpStatusCode.OK, adminRes.StatusCode);
    }

    // [Item 7] Atomic integer OCC Version eliminates 1-second timestamp blind window on rapid edits
    [Fact]
    public async Task Item7_OccVersion_DetectsRapidSubSecondEdits_InVerifyAndCheckout()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("admin_occ", "aocc@ter.com", "AdminPass123!", role: "admin");
        factory.SeedUser("buyer_occ", "bocc@ter.com", "Password123!");
        var skin = factory.SeedSkin("phantom", "Phantom", price: 80000m, status: "active");

        var client = factory.CreateClient();
        var adminToken = await LoginAndGetTokenAsync(client, "admin_occ", "AdminPass123!");
        var buyerToken = await LoginAndGetTokenAsync(client, "buyer_occ", "Password123!");

        // Buyer snapshots Version = 1
        var detail = await client.GetFromJsonAsync<ApiResponse<PublicSkinResponse>>("/api/store/skins/phantom", JsonOpts);
        Assert.Equal(1L, detail!.Data!.Version);

        // Admin edits description immediately (same second!) -> Version bumps 1 -> 2
        var editRes = await client.SendAsync(Authorized(HttpMethod.Put, $"/api/admin/store/skins/{skin.Id}", adminToken, new UpdateSkinRequest
        {
            Description = "Updated within milliseconds"
        }));
        Assert.Equal(HttpStatusCode.OK, editRes.StatusCode);
        var edited = await editRes.Content.ReadFromJsonAsync<ApiResponse<SkinResponse>>(JsonOpts);
        Assert.Equal(2L, edited!.Data!.Version);

        // Verify with stale ExpectedVersion = 1 immediately fails even though Price is unchanged and < 1s elapsed
        var verifyStale = await client.SendAsync(Authorized(HttpMethod.Post, "/api/store/skins/phantom/verify", buyerToken, new VerifySkinForCheckoutRequest
        {
            ExpectedPrice = 80000m,
            ExpectedVersion = 1L
        }));
        var verifyStaleBody = await verifyStale.Content.ReadFromJsonAsync<ApiResponse<VerifySkinForCheckoutResponse>>(JsonOpts);
        Assert.False(verifyStaleBody!.Data!.CanPurchase);

        // Checkout with stale ExpectedVersion = 1 returns 409 Conflict and creates zero orders
        var checkoutStale = await client.SendAsync(Authorized(HttpMethod.Post, "/api/payments/checkout", buyerToken, new CreateCheckoutRequest
        {
            ItemKey = "phantom",
            Amount = 80000m,
            ExpectedVersion = 1L
        }));
        Assert.Equal(HttpStatusCode.Conflict, checkoutStale.StatusCode);
        Assert.Empty(await factory.Payments.GetAllPaymentsAsync());

        // Verify with fresh ExpectedVersion = 2 succeeds
        var verifyFresh = await client.SendAsync(Authorized(HttpMethod.Post, "/api/store/skins/phantom/verify", buyerToken, new VerifySkinForCheckoutRequest
        {
            ExpectedPrice = 80000m,
            ExpectedVersion = 2L
        }));
        var verifyFreshBody = await verifyFresh.Content.ReadFromJsonAsync<ApiResponse<VerifySkinForCheckoutResponse>>(JsonOpts);
        Assert.True(verifyFreshBody!.Data!.CanPurchase);
    }

    // [Item 8] AdminStore GetStoreStats uses DB Aggregation (never GetAllPaymentsAsync) + 45s cache + invalidation
    [Fact]
    public async Task Item8_AdminStoreStats_UsesAggregationPipelineAndMemoryCache_WithoutFullCollectionScan()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("admin_stats", "astats@ter.com", "AdminPass123!", role: "admin");
        factory.SeedSkin("s_act", "Active", price: 50000m, status: "active");
        factory.SeedSkin("s_hid", "Hidden", price: 60000m, status: "hidden");

        await factory.Payments.CreateAsync(new Payment
        {
            Id = ObjectId.GenerateNewId().ToString(),
            UserId = ObjectId.GenerateNewId().ToString(),
            OrderCode = 900001,
            Amount = 50000m,
            Status = PaymentStatus.Paid
        });
        await factory.Payments.CreateAsync(new Payment
        {
            Id = ObjectId.GenerateNewId().ToString(),
            UserId = ObjectId.GenerateNewId().ToString(),
            OrderCode = 900002,
            Amount = 60000m,
            Status = PaymentStatus.Pending
        });

        var client = factory.CreateClient();
        var adminToken = await LoginAndGetTokenAsync(client, "admin_stats", "AdminPass123!");

        var res1 = await client.SendAsync(Authorized(HttpMethod.Get, "/api/admin/store/stats", adminToken));
        Assert.Equal(HttpStatusCode.OK, res1.StatusCode);
        var stats1 = await res1.Content.ReadFromJsonAsync<ApiResponse<AdminStoreStatsResponse>>(JsonOpts);
        Assert.Equal(50000m, stats1!.Data!.TotalRevenue);
        Assert.Equal(2, stats1.Data.TotalOrders);
        Assert.Equal(1, stats1.Data.ActiveSkinsCount);
        Assert.Equal(2, stats1.Data.TotalSkinsCount);

        // Must have used GetStoreStatsAsync() and NEVER GetAllPaymentsAsync()
        Assert.Equal(1, factory.Payments.GetStoreStatsCallCount);
        Assert.Equal(0, factory.Payments.GetAllPaymentsCallCount);

        // Second call hits IMemoryCache (still 1 DB aggregation call)
        var res2 = await client.SendAsync(Authorized(HttpMethod.Get, "/api/admin/store/stats", adminToken));
        Assert.Equal(HttpStatusCode.OK, res2.StatusCode);
        Assert.Equal(1, factory.Payments.GetStoreStatsCallCount);

        // Cancelling an order invalidates ter_admin_store_stats cache
        var cancelRes = await client.SendAsync(Authorized(HttpMethod.Put, "/api/admin/store/orders/900002/cancel", adminToken, "cancel test"));
        Assert.Equal(HttpStatusCode.OK, cancelRes.StatusCode);

        var res3 = await client.SendAsync(Authorized(HttpMethod.Get, "/api/admin/store/stats", adminToken));
        Assert.Equal(HttpStatusCode.OK, res3.StatusCode);
        Assert.Equal(2, factory.Payments.GetStoreStatsCallCount);
    }

    // [Item 9] AdminStore GetSkins delegates filter, Regex.Escape search, CreatedAt DESC + Id DESC sort & paging to DB
    [Fact]
    public async Task Item9_AdminStoreGetSkins_FiltersSortsPaginatesInRepository_AndEscapesRegexSearch()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("admin_pg", "apg@ter.com", "AdminPass123!", role: "admin");

        var baseTime = new DateTime(2026, 7, 1, 10, 0, 0, DateTimeKind.Utc);
        var s1 = factory.SeedSkin("suit_a", "Suit [Mk.1]", price: 20000m, status: "active");
        s1.CreatedAt = baseTime;
        var s2 = factory.SeedSkin("suit_b", "Suit (Mk.2)", price: 30000m, status: "active");
        s2.CreatedAt = baseTime;
        var s3 = factory.SeedSkin("suit_c", "Suit Mk.3", price: 40000m, status: "hidden");
        s3.CreatedAt = baseTime.AddHours(1);

        var client = factory.CreateClient();
        var adminToken = await LoginAndGetTokenAsync(client, "admin_pg", "AdminPass123!");

        // Page 1, limit 2 -> newest first (suit_c), deterministic tie-breaker _id DESC for s1/s2, pagination headers set
        var page1Res = await client.SendAsync(Authorized(HttpMethod.Get, "/api/admin/store/skins?page=1&limit=2", adminToken));
        Assert.Equal(HttpStatusCode.OK, page1Res.StatusCode);
        Assert.Equal("3", page1Res.Headers.GetValues("X-Total-Count").Single());
        Assert.Equal("1", page1Res.Headers.GetValues("X-Page").Single());
        Assert.Equal("2", page1Res.Headers.GetValues("X-Limit").Single());
        Assert.Equal("2", page1Res.Headers.GetValues("X-Total-Pages").Single());
        var page1Body = await page1Res.Content.ReadFromJsonAsync<ApiResponse<List<SkinResponse>>>(JsonOpts);
        Assert.Equal(2, page1Body!.Data!.Count);
        Assert.Equal("suit_c", page1Body.Data[0].ItemKey);

        // Regex metacharacters "[Mk.1]" must NOT throw or act as wildcard regex (must match only s1 literally)
        var regexRes = await client.SendAsync(Authorized(HttpMethod.Get, "/api/admin/store/skins?search=[Mk.1]", adminToken));
        Assert.Equal(HttpStatusCode.OK, regexRes.StatusCode);
        var regexBody = await regexRes.Content.ReadFromJsonAsync<ApiResponse<List<SkinResponse>>>(JsonOpts);
        var matched = Assert.Single(regexBody!.Data!);
        Assert.Equal("suit_a", matched.ItemKey);
        Assert.True(factory.Skins.GetPagedCallCount >= 2);
    }
}
