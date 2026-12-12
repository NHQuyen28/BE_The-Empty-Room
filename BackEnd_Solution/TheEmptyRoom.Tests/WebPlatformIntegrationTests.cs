using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using TheEmptyRoom.CoreAPI.DTOs.Requests;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.Infrastructure.Models;
using Xunit;

namespace TheEmptyRoom.Tests;

/// <summary>
/// SEP490 Report 5 — Full HTTP Pipeline Integration, State Transition & Auto NFR Tests for Web Platform.
/// Covers 14 Feature Integration TCs (TC-133..176), 6 State Transition TCs (TC-180..185),
/// and 3 Auto NFR System TCs (TC-186..188).
/// </summary>
public class WebPlatformIntegrationTests
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    private static async Task<string> LoginAndGetTokenAsync(HttpClient client, string username, string password, string platform = "web")
    {
        var res = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            UsernameOrEmail = username,
            Password = password,
            Platform = platform
        });
        res.EnsureSuccessStatusCode();
        var body = await res.Content.ReadFromJsonAsync<ApiResponse<AuthResponse>>(JsonOpts);
        Assert.NotNull(body?.Data?.Token);
        return body!.Data!.Token;
    }

    private static HttpRequestMessage Authorized(HttpMethod method, string url, string token, object? jsonBody = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (jsonBody != null)
            req.Content = JsonContent.Create(jsonBody);
        return req;
    }

    #region F-16 Integration (TC-133, TC-134)

    [Fact]
    [Trait("TC", "TC-133")]
    [Trait("Covers", "F-16")]
    [Trait("Level", "Integration")]
    public async Task TC133_RejectedInput_GetNewsInvalidOrMissingId_Returns404()
    {
        using var factory = new WebPlatformTestFactory();
        var client = factory.CreateClient();

        var res = await client.GetAsync("/api/news/invalid-object-id-xyz");
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    [Trait("TC", "TC-134")]
    [Trait("Covers", "F-16")]
    [Trait("Level", "Integration")]
    public async Task TC134_MissingPermission_UnauthenticatedDraftNewsAndAdminNews_Denied()
    {
        using var factory = new WebPlatformTestFactory();
        var draft = factory.SeedNews("Secret Draft", status: "draft");
        var client = factory.CreateClient();

        var publicDraftRes = await client.GetAsync($"/api/news/{draft.Id}");
        Assert.Equal(HttpStatusCode.NotFound, publicDraftRes.StatusCode);

        var adminListRes = await client.GetAsync("/api/admin/news");
        Assert.Equal(HttpStatusCode.Unauthorized, adminListRes.StatusCode);
    }

    #endregion

    #region F-17 Integration (TC-140, TC-141)

    [Fact]
    [Trait("TC", "TC-140")]
    [Trait("Covers", "F-17")]
    [Trait("Level", "Integration")]
    public async Task TC140_RejectedInput_DuplicateRegister400_AndDuplicateWebLogin409()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("dup_user", "dup@ter.com", "Password123!");
        var client = factory.CreateClient();

        var dupReg = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Username = "dup_user",
            Email = "another@ter.com",
            Password = "Password123!"
        });
        Assert.Equal(HttpStatusCode.BadRequest, dupReg.StatusCode);

        // First web login succeeds, second web login returns 409 Conflict
        _ = await LoginAndGetTokenAsync(client, "dup_user", "Password123!", "web");
        var secondLogin = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            UsernameOrEmail = "dup_user",
            Password = "Password123!",
            Platform = "web"
        });
        Assert.Equal(HttpStatusCode.Conflict, secondLogin.StatusCode);
    }

    [Fact]
    [Trait("TC", "TC-141")]
    [Trait("Covers", "F-17")]
    [Trait("Level", "Integration")]
    public async Task TC141_MissingPermission_UnauthenticatedSsoCodeAndRevokedSessionHeartbeat_Returns401()
    {
        using var factory = new WebPlatformTestFactory();
        var user = factory.SeedUser("sess_user", "sess@ter.com", "Password123!");
        var client = factory.CreateClient();

        // Unauthenticated SSO code generation -> 401
        var unauthSso = await client.PostAsync("/api/auth/sso-code", null);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthSso.StatusCode);

        // Login -> revoke session via logout -> old token fails OnTokenValidated with 401
        var token = await LoginAndGetTokenAsync(client, "sess_user", "Password123!", "web");
        var logoutRes = await client.SendAsync(Authorized(HttpMethod.Post, "/api/auth/logout", token));
        Assert.Equal(HttpStatusCode.OK, logoutRes.StatusCode);

        var revokedHeartbeat = await client.SendAsync(Authorized(HttpMethod.Post, "/api/auth/heartbeat", token));
        Assert.Equal(HttpStatusCode.Unauthorized, revokedHeartbeat.StatusCode);
    }

    #endregion

    #region F-18 Integration (TC-147, TC-148)

    [Fact]
    [Trait("TC", "TC-147")]
    [Trait("Covers", "F-18")]
    [Trait("Level", "Integration")]
    public async Task TC147_RejectedInput_WrongCurrentPassword400_AndInvalidUserId404()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("prof_u", "prof@ter.com", "Password123!");
        var client = factory.CreateClient();
        var token = await LoginAndGetTokenAsync(client, "prof_u", "Password123!");

        var wrongPass = await client.SendAsync(Authorized(HttpMethod.Put, "/api/user/change-password", token, new ChangePasswordRequest
        {
            CurrentPassword = "WrongPassword!",
            NewPassword = "NewPassword456!"
        }));
        Assert.Equal(HttpStatusCode.BadRequest, wrongPass.StatusCode);

        var invalidId = await client.SendAsync(Authorized(HttpMethod.Get, "/api/users/not-a-valid-objectid", token));
        Assert.Equal(HttpStatusCode.NotFound, invalidId.StatusCode);
    }

    [Fact]
    [Trait("TC", "TC-148")]
    [Trait("Covers", "F-18")]
    [Trait("Level", "Integration")]
    public async Task TC148_MissingPermission_UnauthenticatedProfile401_AndCrossUserEmailMasked()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("user_a", "a@ter.com", "Password123!");
        var userB = factory.SeedUser("user_b", "secret_b@ter.com", "Password123!");
        var client = factory.CreateClient();

        var unauth = await client.GetAsync("/api/user/profile");
        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

        var tokenA = await LoginAndGetTokenAsync(client, "user_a", "Password123!");
        var crossRes = await client.SendAsync(Authorized(HttpMethod.Get, $"/api/users/{userB.Id}", tokenA));
        Assert.Equal(HttpStatusCode.OK, crossRes.StatusCode);
        using var doc = JsonDocument.Parse(await crossRes.Content.ReadAsStringAsync());
        var data = doc.RootElement.GetProperty("data");
        Assert.Equal(userB.Id, data.GetProperty("id").GetString());
        Assert.Equal("user_b", data.GetProperty("username").GetString());
        Assert.False(data.TryGetProperty("email", out _));
        Assert.False(data.TryGetProperty("ownedItemKeys", out _));
        Assert.False(data.TryGetProperty("totalSpent", out _));
        Assert.False(data.TryGetProperty("orderCount", out _));
        Assert.False(data.TryGetProperty("banInfo", out _));
        Assert.False(data.TryGetProperty("status", out _));
        Assert.False(data.TryGetProperty("role", out _));
    }

    #endregion

    #region F-19 Integration (TC-154, TC-155)

    [Fact]
    [Trait("TC", "TC-154")]
    [Trait("Covers", "F-19")]
    [Trait("Level", "Integration")]
    public async Task TC154_RejectedInput_AlreadyOwnedOrHiddenCheckout409_AndInvalidWebhook400()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("buyer", "buyer@ter.com", "Password123!", ownedItems: new List<string> { "kane", "soldier" });
        factory.SeedSkin("soldier", "Soldier", 50000, status: "active");
        factory.SeedSkin("secret_skin", "Secret", 50000, status: "hidden");
        var client = factory.CreateClient();
        var token = await LoginAndGetTokenAsync(client, "buyer", "Password123!");

        var dupRes = await client.SendAsync(Authorized(HttpMethod.Post, "/api/payment/payos/create-link", token, new CreateCheckoutRequest { ItemKey = "soldier" }));
        Assert.Equal(HttpStatusCode.Conflict, dupRes.StatusCode);

        var hiddenRes = await client.SendAsync(Authorized(HttpMethod.Post, "/api/payment/payos/create-link", token, new CreateCheckoutRequest { ItemKey = "secret_skin" }));
        Assert.Equal(HttpStatusCode.Conflict, hiddenRes.StatusCode);

        var badWebhook = await client.PostAsJsonAsync("/api/payment/payos/webhook", new
        {
            code = "00",
            desc = "success",
            success = true,
            signature = "tampered-invalid-hmac",
            data = new { orderCode = 99999, amount = 50000, description = "test", code = "00" }
        });
        Assert.Equal(HttpStatusCode.BadRequest, badWebhook.StatusCode);
    }

    [Fact]
    [Trait("TC", "TC-155")]
    [Trait("Covers", "F-19")]
    [Trait("Level", "Integration")]
    public async Task TC155_MissingPermission_UnauthenticatedCheckout401_AndCrossUserOrderIsolated404()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("user_a", "ua@ter.com", "Password123!");
        var userB = factory.SeedUser("user_b", "ub@ter.com", "Password123!");
        factory.SeedPayment(userB.Id!, orderCode: 888888, status: PaymentStatus.Paid);
        var client = factory.CreateClient();

        var unauth = await client.PostAsJsonAsync("/api/payment/payos/create-link", new CreateCheckoutRequest { ItemKey = "soldier" });
        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

        var tokenA = await LoginAndGetTokenAsync(client, "user_a", "Password123!");
        var crossOrder = await client.SendAsync(Authorized(HttpMethod.Get, "/api/payment/order/888888", tokenA));
        Assert.Equal(HttpStatusCode.NotFound, crossOrder.StatusCode);
    }

    #endregion

    #region F-20 Integration (TC-161, TC-162)

    [Fact]
    [Trait("TC", "TC-161")]
    [Trait("Covers", "F-20")]
    [Trait("Level", "Integration")]
    public async Task TC161_RejectedInput_InvalidChartsQuery400_AndNegativeActivitiesLimitSanitized()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("admin1", "admin1@ter.com", "AdminPass123!", role: "admin");
        var client = factory.CreateClient();
        var adminToken = await LoginAndGetTokenAsync(client, "admin1", "AdminPass123!");

        var badDays = await client.SendAsync(Authorized(HttpMethod.Get, "/api/admin/dashboard/charts?days=invalid_str", adminToken));
        Assert.Equal(HttpStatusCode.BadRequest, badDays.StatusCode);

        var negLimit = await client.SendAsync(Authorized(HttpMethod.Get, "/api/admin/dashboard/activities?limit=-10", adminToken));
        Assert.Equal(HttpStatusCode.OK, negLimit.StatusCode);
    }

    [Fact]
    [Trait("TC", "TC-162")]
    [Trait("Covers", "F-20")]
    [Trait("Level", "Integration")]
    public async Task TC162_MissingPermission_DashboardEndpoints_401WithoutToken_403ForStandardUser()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("normal_u", "nu@ter.com", "Password123!", role: "user");
        var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/admin/dashboard/kpis")).StatusCode);

        var userToken = await LoginAndGetTokenAsync(client, "normal_u", "Password123!");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Authorized(HttpMethod.Get, "/api/admin/dashboard/kpis", userToken))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Authorized(HttpMethod.Get, "/api/admin/dashboard/charts", userToken))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Authorized(HttpMethod.Get, "/api/admin/dashboard/activities", userToken))).StatusCode);
    }

    #endregion

    #region F-21 Integration (TC-168, TC-169)

    [Fact]
    [Trait("TC", "TC-168")]
    [Trait("Covers", "F-21")]
    [Trait("Level", "Integration")]
    public async Task TC168_RejectedInput_CancelMissingOrder404_InvalidSkin400_BanUnknownUser404()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("admin2", "admin2@ter.com", "AdminPass123!", role: "admin");
        factory.SeedSkin("kane", "Kane", 0);
        var client = factory.CreateClient();
        var adminToken = await LoginAndGetTokenAsync(client, "admin2", "AdminPass123!");

        var cancelMissing = await client.SendAsync(Authorized(HttpMethod.Put, "/api/admin/store/orders/nonexistent/cancel", adminToken));
        Assert.Equal(HttpStatusCode.NotFound, cancelMissing.StatusCode);

        var dupSkin = await client.SendAsync(Authorized(HttpMethod.Post, "/api/admin/store/skins", adminToken, new CreateSkinRequest
        {
            ItemKey = "kane",
            Name = "Kane Dup",
            Price = 1000,
            ImageUrls = new List<string> { "/1.png" }
        }));
        Assert.Equal(HttpStatusCode.BadRequest, dupSkin.StatusCode);

        var banUnknown = await client.SendAsync(Authorized(HttpMethod.Post, "/api/admin/users/nonexistent/ban", adminToken, new BanUserRequest
        {
            Reason = "Test",
            Duration = "7d"
        }));
        Assert.Equal(HttpStatusCode.NotFound, banUnknown.StatusCode);
    }

    [Fact]
    [Trait("TC", "TC-169")]
    [Trait("Covers", "F-21")]
    [Trait("Level", "Integration")]
    public async Task TC169_MissingPermission_AdminUsersAndStoreEndpoints_Return403ForStandardUser()
    {
        using var factory = new WebPlatformTestFactory();
        var user = factory.SeedUser("regular_u", "reg@ter.com", "Password123!", role: "user");
        var client = factory.CreateClient();
        var userToken = await LoginAndGetTokenAsync(client, "regular_u", "Password123!");

        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Authorized(HttpMethod.Post, $"/api/admin/users/{user.Id}/ban", userToken, new BanUserRequest { Reason = "x", Duration = "1d" }))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Authorized(HttpMethod.Post, "/api/admin/store/skins", userToken, new CreateSkinRequest { ItemKey = "x", Name = "X", Price = 100, ImageUrls = new() { "/1.png" } }))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Authorized(HttpMethod.Put, "/api/admin/store/orders/123/cancel", userToken))).StatusCode);
    }

    #endregion

    #region F-22 Integration (TC-175, TC-176)

    [Fact]
    [Trait("TC", "TC-175")]
    [Trait("Covers", "F-22")]
    [Trait("Level", "Integration")]
    public async Task TC175_RejectedInput_UploadSkinImageWithoutSkinId400_AndDeleteUnknownNews404()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("admin3", "admin3@ter.com", "AdminPass123!", role: "admin");
        var client = factory.CreateClient();
        var adminToken = await LoginAndGetTokenAsync(client, "admin3", "AdminPass123!");

        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(Encoding.UTF8.GetBytes("pngdata")), "file", "test.png");
        var uploadReq = new HttpRequestMessage(HttpMethod.Post, "/api/upload/skin-image") { Content = form };
        uploadReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var uploadRes = await client.SendAsync(uploadReq);
        Assert.Equal(HttpStatusCode.BadRequest, uploadRes.StatusCode);

        var delRes = await client.SendAsync(Authorized(HttpMethod.Delete, "/api/admin/news/nonexistent-id", adminToken));
        Assert.Equal(HttpStatusCode.NotFound, delRes.StatusCode);
    }

    [Fact]
    [Trait("TC", "TC-176")]
    [Trait("Covers", "F-22")]
    [Trait("Level", "Integration")]
    public async Task TC176_MissingPermission_NonAdminNewsCreateAndUpload_Return403And401()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("u_no_admin", "no@ter.com", "Password123!", role: "user");
        var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/admin/news", new CreateNewsPostRequest { Title = "T", Category = "patch", Summary = "S", BodyText = "B" })).StatusCode);

        var userToken = await LoginAndGetTokenAsync(client, "u_no_admin", "Password123!");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Authorized(HttpMethod.Post, "/api/admin/news", userToken, new CreateNewsPostRequest { Title = "T", Category = "patch", Summary = "S", BodyText = "B" }))).StatusCode);

        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(Encoding.UTF8.GetBytes("img")), "file", "a.png");
        var upReq = new HttpRequestMessage(HttpMethod.Post, "/api/upload/image") { Content = form };
        upReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(upReq)).StatusCode);
    }

    #endregion

    #region State Transitions TR-13 .. TR-18 (TC-180 .. TC-185)

    [Fact]
    [Trait("TC", "TC-180")]
    [Trait("Covers", "TR-13")]
    [Trait("Level", "Integration")]
    public async Task TC180_TR13_UserActiveToBannedBlocksLogin403_ThenUnbanRestores200()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("admin_tr13", "atr13@ter.com", "AdminPass123!", role: "admin");
        var target = factory.SeedUser("target_u", "target@ter.com", "Password123!");
        var client = factory.CreateClient();
        var adminToken = await LoginAndGetTokenAsync(client, "admin_tr13", "AdminPass123!");

        // ACTIVE -> BANNED
        var banRes = await client.SendAsync(Authorized(HttpMethod.Post, $"/api/admin/users/{target.Id}/ban", adminToken, new BanUserRequest { Reason = "Cheating", Duration = "7d" }));
        Assert.Equal(HttpStatusCode.OK, banRes.StatusCode);

        // Login blocked with 403
        var bannedLogin = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest { UsernameOrEmail = "target_u", Password = "Password123!", Platform = "web" });
        Assert.Equal(HttpStatusCode.Forbidden, bannedLogin.StatusCode);

        // BANNED -> ACTIVE
        var unbanRes = await client.SendAsync(Authorized(HttpMethod.Post, $"/api/admin/users/{target.Id}/unban", adminToken));
        Assert.Equal(HttpStatusCode.OK, unbanRes.StatusCode);

        // Login restored with 200
        var restoredLogin = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest { UsernameOrEmail = "target_u", Password = "Password123!", Platform = "web" });
        Assert.Equal(HttpStatusCode.OK, restoredLogin.StatusCode);
    }

    [Fact]
    [Trait("TC", "TC-181")]
    [Trait("Covers", "TR-14")]
    [Trait("Level", "Integration")]
    public async Task TC181_TR14_WebSessionLifecycle_IsolatedFromGameAndRestoredAfterLogout()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("multi_sess", "ms@ter.com", "Password123!");
        var client = factory.CreateClient();

        // Offline -> WebOnline
        var webToken = await LoginAndGetTokenAsync(client, "multi_sess", "Password123!", "web");

        // Duplicate web login rejected (409)
        var dupWeb = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest { UsernameOrEmail = "multi_sess", Password = "Password123!", Platform = "web" });
        Assert.Equal(HttpStatusCode.Conflict, dupWeb.StatusCode);

        // Parallel game login allowed (200)
        var gameLogin = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest { UsernameOrEmail = "multi_sess", Password = "Password123!", Platform = "game" });
        Assert.Equal(HttpStatusCode.OK, gameLogin.StatusCode);

        // Logout web -> Offline -> new web login succeeds (200)
        var logout = await client.SendAsync(Authorized(HttpMethod.Post, "/api/auth/logout", webToken));
        Assert.Equal(HttpStatusCode.OK, logout.StatusCode);

        var reLogin = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest { UsernameOrEmail = "multi_sess", Password = "Password123!", Platform = "web" });
        Assert.Equal(HttpStatusCode.OK, reLogin.StatusCode);
    }

    [Fact]
    [Trait("TC", "TC-182")]
    [Trait("Covers", "TR-15")]
    [Trait("Level", "Integration")]
    public async Task TC182_TR15_SsoCodeSingleUse_IssuedConsumedAndReplayRejected401()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("sso_player", "sso@ter.com", "Password123!");
        var client = factory.CreateClient();
        var gameToken = await LoginAndGetTokenAsync(client, "sso_player", "Password123!", "game");

        // Issued
        var codeRes = await client.SendAsync(Authorized(HttpMethod.Post, "/api/auth/sso-code", gameToken));
        Assert.Equal(HttpStatusCode.OK, codeRes.StatusCode);
        var ssoBody = await codeRes.Content.ReadFromJsonAsync<ApiResponse<SsoCodeResponse>>(JsonOpts);
        Assert.Equal(60, ssoBody!.Data!.ExpiresInSeconds);
        var code = ssoBody.Data.Code;

        // Consumed (first exchange succeeds)
        var firstExchange = await client.PostAsJsonAsync("/api/auth/sso-exchange", new SsoExchangeRequest { Code = code });
        Assert.Equal(HttpStatusCode.OK, firstExchange.StatusCode);

        // Replay rejected (401)
        var replay = await client.PostAsJsonAsync("/api/auth/sso-exchange", new SsoExchangeRequest { Code = code });
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
    }

    [Fact]
    [Trait("TC", "TC-183")]
    [Trait("Covers", "TR-16")]
    [Trait("Level", "Integration")]
    public async Task TC183_TR16_PaymentOrderPendingToCancel_AndPaidOrderCannotBeCancelled()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("admin_tr16", "atr16@ter.com", "AdminPass123!", role: "admin");
        var buyer = factory.SeedUser("buyer_tr16", "btr16@ter.com", "Password123!");
        var pendingForGatewayAbort = factory.SeedPayment(buyer.Id!, orderCode: 555001, status: PaymentStatus.Pending);
        var pendingForAdminCancel = factory.SeedPayment(buyer.Id!, orderCode: 555003, status: PaymentStatus.Pending);
        var paidOrder = factory.SeedPayment(buyer.Id!, orderCode: 555002, status: PaymentStatus.Paid);
        var client = factory.CreateClient();
        var adminToken = await LoginAndGetTokenAsync(client, "admin_tr16", "AdminPass123!");

        // Anonymous PayOS redirect /api/payments/cancel MUST NOT mutate DB status (H2 security fix)
        var cancelCb = await client.GetAsync($"/api/payments/cancel?orderCode={pendingForGatewayAbort.OrderCode}");
        Assert.Equal(HttpStatusCode.OK, cancelCb.StatusCode);
        Assert.Equal(PaymentStatus.Pending, (await factory.Payments.GetByOrderCodeAsync(pendingForGatewayAbort.OrderCode))!.Status);

        // Transition pendingForGatewayAbort to Failed via server-side MarkFailedAsync (e.g. verified PayOS webhook/expiry)
        await factory.Payments.MarkFailedAsync(pendingForGatewayAbort.OrderCode, "PayOS webhook failure");
        Assert.Equal(PaymentStatus.Failed, (await factory.Payments.GetByOrderCodeAsync(pendingForGatewayAbort.OrderCode))!.Status);

        // pending -> cancel via Admin manual cancel
        var adminCancelPending = await client.SendAsync(Authorized(HttpMethod.Put, $"/api/admin/store/orders/{pendingForAdminCancel.Id}/cancel", adminToken));
        Assert.Equal(HttpStatusCode.OK, adminCancelPending.StatusCode);
        Assert.Equal(PaymentStatus.Cancelled, (await factory.Payments.GetByOrderCodeAsync(pendingForAdminCancel.OrderCode))!.Status);

        // failed -> admin cancel rejected (409 Conflict) — terminal state is immutable
        var cancelFailed = await client.SendAsync(Authorized(HttpMethod.Put, $"/api/admin/store/orders/{pendingForGatewayAbort.Id}/cancel", adminToken));
        Assert.Equal(HttpStatusCode.Conflict, cancelFailed.StatusCode);
        Assert.Equal(PaymentStatus.Failed, (await factory.Payments.GetByOrderCodeAsync(pendingForGatewayAbort.OrderCode))!.Status);

        // success/Paid -> cancel rejected (409 Conflict)
        var cancelPaid = await client.SendAsync(Authorized(HttpMethod.Put, $"/api/admin/store/orders/{paidOrder.Id}/cancel", adminToken));
        Assert.Equal(HttpStatusCode.Conflict, cancelPaid.StatusCode);
        Assert.Equal(PaymentStatus.Paid, (await factory.Payments.GetByOrderCodeAsync(paidOrder.OrderCode))!.Status);
    }

    [Fact]
    [Trait("TC", "TC-184")]
    [Trait("Covers", "TR-17")]
    [Trait("Level", "Integration")]
    public async Task TC184_TR17_SkinActiveToHidden_InvalidatesCacheAndBlocksCheckout()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("admin_tr17", "atr17@ter.com", "AdminPass123!", role: "admin");
        factory.SeedUser("buyer_tr17", "btr17@ter.com", "Password123!");
        var skin = factory.SeedSkin("vanguard", "Vanguard", 99000, status: "active");
        var client = factory.CreateClient();
        var adminToken = await LoginAndGetTokenAsync(client, "admin_tr17", "AdminPass123!");
        var buyerToken = await LoginAndGetTokenAsync(client, "buyer_tr17", "Password123!");

        // Prime cache
        var initialList = await client.GetFromJsonAsync<ApiResponse<List<PublicSkinResponse>>>("/api/store/skins", JsonOpts);
        Assert.Contains(initialList!.Data!, s => s.ItemKey == "vanguard");

        // Toggle active -> hidden (invalidates ter_active_skins cache)
        var hideRes = await client.SendAsync(Authorized(HttpMethod.Patch, $"/api/admin/store/skins/{skin.Id}/status", adminToken, new SkinStatusRequest { Status = "hidden" }));
        Assert.Equal(HttpStatusCode.OK, hideRes.StatusCode);

        var afterHide = await client.GetFromJsonAsync<ApiResponse<List<PublicSkinResponse>>>("/api/store/skins", JsonOpts);
        Assert.DoesNotContain(afterHide!.Data!, s => s.ItemKey == "vanguard");

        // Checkout blocked while hidden (409)
        var checkoutHidden = await client.SendAsync(Authorized(HttpMethod.Post, "/api/payment/payos/create-link", buyerToken, new CreateCheckoutRequest { ItemKey = "vanguard" }));
        Assert.Equal(HttpStatusCode.Conflict, checkoutHidden.StatusCode);
    }

    [Fact]
    [Trait("TC", "TC-185")]
    [Trait("Covers", "TR-18")]
    [Trait("Level", "Integration")]
    public async Task TC185_TR18_NewsDraftPublishedDraftTransitions_AndInvalidStatus400()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("admin_tr18", "atr18@ter.com", "AdminPass123!", role: "admin");
        var post = factory.SeedNews("Lifecycle Post", status: "draft");
        var client = factory.CreateClient();
        var adminToken = await LoginAndGetTokenAsync(client, "admin_tr18", "AdminPass123!");

        // Draft hidden on public API (404)
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/news/{post.Id}")).StatusCode);

        // draft -> published
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Authorized(HttpMethod.Patch, $"/api/admin/news/{post.Id}/status", adminToken, new NewsStatusRequest { Status = "published" }))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/news/{post.Id}")).StatusCode);

        // published -> draft
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Authorized(HttpMethod.Patch, $"/api/admin/news/{post.Id}/status", adminToken, new NewsStatusRequest { Status = "draft" }))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/news/{post.Id}")).StatusCode);

        // invalid status -> 400
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(Authorized(HttpMethod.Patch, $"/api/admin/news/{post.Id}/status", adminToken, new NewsStatusRequest { Status = "deleted" }))).StatusCode);
    }

    #endregion

    #region Auto NFR System Tests (TC-186, TC-187, TC-188)

    [Fact]
    [Trait("TC", "TC-186")]
    [Trait("Covers", "NFR-05")]
    [Trait("Level", "System")]
    public async Task TC186_NFR05_HealthEndpointAndFrontendCorsPolicy_Verified()
    {
        using var factory = new WebPlatformTestFactory();
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        // /healthz returns 200 healthy
        var health = await client.GetAsync("/healthz");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        var healthText = await health.Content.ReadAsStringAsync();
        Assert.Contains("healthy", healthText, StringComparison.OrdinalIgnoreCase);

        // CORS allows https://fe-the-empty-room.vercel.app
        var allowedCorsReq = new HttpRequestMessage(HttpMethod.Get, "/api/news");
        allowedCorsReq.Headers.Add("Origin", "https://fe-the-empty-room.vercel.app");
        var allowedCorsRes = await client.SendAsync(allowedCorsReq);
        Assert.True(allowedCorsRes.Headers.TryGetValues("Access-Control-Allow-Origin", out var origins));
        Assert.Contains("https://fe-the-empty-room.vercel.app", origins);

        // CORS does NOT allow untrusted origin
        var blockedCorsReq = new HttpRequestMessage(HttpMethod.Get, "/api/news");
        blockedCorsReq.Headers.Add("Origin", "https://evil-phishing.example.com");
        var blockedCorsRes = await client.SendAsync(blockedCorsReq);
        Assert.False(blockedCorsRes.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    [Trait("TC", "TC-187")]
    [Trait("Covers", "NFR-06")]
    [Trait("Level", "System")]
    public async Task TC187_NFR06_RateLimitingOtpAndAuthLimiters_Return429AndRejectInvalidJwt()
    {
        using var factory = new WebPlatformTestFactory();
        var client = factory.CreateClient();

        // Tampered JWT rejected with 401
        var badJwtReq = Authorized(HttpMethod.Get, "/api/user/profile", "eyJhbGciOiJIUzI1NiJ9.tampered.sig");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(badJwtReq)).StatusCode);

        // otp-limiter: 5 permits/min -> 6th request returns 429 TooManyRequests
        HttpStatusCode lastOtpStatus = HttpStatusCode.OK;
        for (int i = 0; i < 6; i++)
        {
            var r = await client.PostAsJsonAsync("/api/auth/forgot-password", new ForgotPasswordRequest { Email = "nobody@ter.com" });
            lastOtpStatus = r.StatusCode;
        }
        Assert.Equal(HttpStatusCode.TooManyRequests, lastOtpStatus);

        // auth-limiter: 15 permits/min -> 16th request returns 429 TooManyRequests
        HttpStatusCode lastAuthStatus = HttpStatusCode.Unauthorized;
        for (int i = 0; i < 16; i++)
        {
            var r = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest { UsernameOrEmail = "x", Password = "y" });
            lastAuthStatus = r.StatusCode;
        }
        Assert.Equal(HttpStatusCode.TooManyRequests, lastAuthStatus);
    }

    [Fact]
    [Trait("TC", "TC-188")]
    [Trait("Covers", "NFR-07")]
    [Trait("Level", "System")]
    public async Task TC188_NFR07_CachingAndResponseLatency_MeetsThresholds()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedSkin("kane", "Kane", 0);
        factory.SeedNews("Cached News", status: "published");
        var client = factory.CreateClient();

        // Warm up MVC pipeline once before timing warm cached reads (matches NFR-07 warm target)
        _ = await client.GetAsync("/healthz");

        var sw = Stopwatch.StartNew();
        var s1 = await client.GetAsync("/api/store/skins");
        var s2 = await client.GetAsync("/api/store/skins");
        var n1 = await client.GetAsync("/api/news");
        var n2 = await client.GetAsync("/api/news");
        sw.Stop();

        Assert.Equal(HttpStatusCode.OK, s1.StatusCode);
        Assert.Equal(HttpStatusCode.OK, s2.StatusCode);
        Assert.Equal(HttpStatusCode.OK, n1.StatusCode);
        Assert.Equal(HttpStatusCode.OK, n2.StatusCode);

        // IMemoryCache served 2nd request without querying repositories again
        Assert.Equal(1, factory.Skins.GetActiveCallCount);
        Assert.Equal(1, factory.News.GetPublishedCallCount);
        Assert.True(sw.ElapsedMilliseconds <= 1000, $"Expected <= 1000ms, got {sw.ElapsedMilliseconds}ms");
    }

    #endregion
}
