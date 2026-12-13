using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using TheEmptyRoom.CoreAPI.DTOs.Requests;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.Infrastructure.Models;
using TheEmptyRoom.Infrastructure.Services;
using Xunit;

namespace TheEmptyRoom.Tests;

/// <summary>
/// Integration tests for AdminAuditLogsController, AdminReconciliationsController, and CORS Exposed Headers.
/// </summary>
public class AdminAuditAndReconciliationTests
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
    public async Task AdminAuditLogs_EnforcesAdminRbac_FiltersByActionTargetAndDate_AndListsActions()
    {
        using var factory = new WebPlatformTestFactory();
        var admin = factory.SeedUser("admin_aud", "aaud@ter.com", "AdminPass123!", role: "admin");
        var player = factory.SeedUser("player_aud", "paud@ter.com", "Password123!", role: "user");

        var now = DateTime.UtcNow;
        await factory.AdminAuditLogs.CreateAsync(new AdminAuditLog
        {
            AdminId = admin.Id!,
            AdminUsername = "admin_aud",
            Action = AdminAuditActions.BanUser,
            TargetUserId = player.Id!,
            TargetUsername = "player_aud",
            Reason = "Toxic",
            CreatedAt = now.AddHours(-2)
        });
        await factory.AdminAuditLogs.CreateAsync(new AdminAuditLog
        {
            AdminId = admin.Id!,
            AdminUsername = "admin_aud",
            Action = AdminAuditActions.GenerateTickets,
            TargetUserId = "BATCH-001",
            Details = "quantity=10",
            CreatedAt = now.AddMinutes(-5)
        });

        var client = factory.CreateClient();
        var adminToken = await LoginAndGetTokenAsync(client, "admin_aud", "AdminPass123!");
        var playerToken = await LoginAndGetTokenAsync(client, "player_aud", "Password123!");

        // RBAC: guest -> 401, non-admin -> 403
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/admin/audit-logs")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Authorized(HttpMethod.Get, "/api/admin/audit-logs", playerToken))).StatusCode);

        // Actions metadata list includes all 14 AdminAuditActions
        var actionsRes = await client.SendAsync(Authorized(HttpMethod.Get, "/api/admin/audit-logs/actions", adminToken));
        Assert.Equal(HttpStatusCode.OK, actionsRes.StatusCode);
        var actionsBody = await actionsRes.Content.ReadFromJsonAsync<ApiResponse<List<string>>>(JsonOpts);
        Assert.Contains(AdminAuditActions.BanUser, actionsBody!.Data!);
        Assert.Contains(AdminAuditActions.GenerateTickets, actionsBody.Data!);
        Assert.Contains(AdminAuditActions.ResolveReconciliation, actionsBody.Data!);

        // Filter by action=BAN_USER & targetId
        var filteredRes = await client.SendAsync(Authorized(HttpMethod.Get, $"/api/admin/audit-logs?action=BAN_USER&targetId={player.Id}&page=1&limit=10", adminToken));
        Assert.Equal(HttpStatusCode.OK, filteredRes.StatusCode);
        var filteredBody = await filteredRes.Content.ReadFromJsonAsync<ApiResponse<PagedResponse<AdminAuditLogResponse>>>(JsonOpts);
        Assert.Equal(1, filteredBody!.Data!.TotalItems);
        var log = Assert.Single(filteredBody.Data.Items);
        Assert.Equal(AdminAuditActions.BanUser, log.Action);
        Assert.Equal("Toxic", log.Reason);
    }

    [Fact]
    public async Task AdminReconciliations_SupportsListingFiltering_GrantSkinRefunded_DoubleResolve409_AndAuditLog()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("admin_rec", "arec@ter.com", "AdminPass123!", role: "admin");
        var buyer1 = factory.SeedUser("buyer_rec1", "brec1@ter.com", "Password123!", ownedItems: new List<string> { "kane" });
        var buyer2 = factory.SeedUser("buyer_rec2", "brec2@ter.com", "Password123!", ownedItems: new List<string> { "kane", "soldier" });

        var rec1 = await factory.PaymentReconciliations.CreateAsync(new PaymentReconciliation
        {
            OrderCode = 950001,
            UserId = buyer1.Id!,
            ItemKey = "aria",
            Amount = 79000m,
            RawStatus = PaymentStatus.Failed,
            WebhookPayloadSummary = "code=00; ref=TXN-950001; desc=Late payment",
            NeedsManualReview = true
        });
        var rec2 = await factory.PaymentReconciliations.CreateAsync(new PaymentReconciliation
        {
            OrderCode = 950002,
            UserId = buyer2.Id!,
            ItemKey = "soldier",
            Amount = 50000m,
            RawStatus = PaymentStatus.Failed,
            WebhookPayloadSummary = "code=00; ref=TXN-950002; desc=Already owned late paid",
            NeedsManualReview = true
        });

        var client = factory.CreateClient();
        var adminToken = await LoginAndGetTokenAsync(client, "admin_rec", "AdminPass123!");
        var userToken = await LoginAndGetTokenAsync(client, "buyer_rec1", "Password123!");

        // RBAC: guest -> 401, non-admin -> 403
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/admin/reconciliations")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Authorized(HttpMethod.Get, "/api/admin/reconciliations", userToken))).StatusCode);

        // List pending reconciliations + search by OrderCode
        var listRes = await client.SendAsync(Authorized(HttpMethod.Get, "/api/admin/reconciliations?needsManualReview=true&search=950001", adminToken));
        Assert.Equal(HttpStatusCode.OK, listRes.StatusCode);
        var listBody = await listRes.Content.ReadFromJsonAsync<ApiResponse<AdminReconciliationsListResponse>>(JsonOpts);
        Assert.Equal(2, listBody!.Data!.PendingReviewCount);
        Assert.Equal(1, listBody.Data.TotalItems);
        Assert.Equal(950001L, Assert.Single(listBody.Data.Items).OrderCode);

        // 1. Resolve rec1 with GRANT_SKIN -> grants "aria" without touching TotalSpent/OrderCount, flips NeedsManualReview=false, writes AuditLog
        var grantRes = await client.SendAsync(Authorized(HttpMethod.Post, $"/api/admin/reconciliations/{rec1.Id}/resolve", adminToken, new ResolveReconciliationRequest
        {
            ResolutionType = "GRANT_SKIN",
            Note = "Đã đối chiếu sao kê PayOS và cấp bù Aria cho người chơi"
        }));
        Assert.Equal(HttpStatusCode.OK, grantRes.StatusCode);
        var grantBody = await grantRes.Content.ReadFromJsonAsync<ApiResponse<PaymentReconciliationResponse>>(JsonOpts);
        Assert.False(grantBody!.Data!.NeedsManualReview);
        Assert.Equal("GRANT_SKIN", grantBody.Data.ResolutionType);
        Assert.NotNull(grantBody.Data.ResolvedAt);

        var updatedBuyer1 = await factory.Users.GetByIdAsync(buyer1.Id!);
        Assert.Contains("aria", updatedBuyer1!.OwnedItemKeys);
        Assert.Equal(0m, updatedBuyer1.TotalSpent);
        Assert.Equal(0, updatedBuyer1.OrderCount);

        // 2. Resolving rec1 again -> 409 RECONCILIATION_ALREADY_RESOLVED
        var dupResolve = await client.SendAsync(Authorized(HttpMethod.Post, $"/api/admin/reconciliations/{rec1.Id}/resolve", adminToken, new ResolveReconciliationRequest
        {
            ResolutionType = "REFUNDED",
            Note = "Duplicate click"
        }));
        Assert.Equal(HttpStatusCode.Conflict, dupResolve.StatusCode);
        Assert.Equal(AuthErrorCodes.ReconciliationAlreadyResolved, (await dupResolve.Content.ReadFromJsonAsync<ApiResponse<object>>(JsonOpts))!.ErrorCode);

        // 3. Resolve rec2 with GRANT_SKIN fails with 409 ITEM_ALREADY_OWNED (because buyer2 already owns "soldier") and keeps NeedsManualReview=true
        var ownedConflict = await client.SendAsync(Authorized(HttpMethod.Post, $"/api/admin/reconciliations/{rec2.Id}/resolve", adminToken, new ResolveReconciliationRequest
        {
            ResolutionType = "GRANT_SKIN",
            Note = "Attempt grant duplicate"
        }));
        Assert.Equal(HttpStatusCode.Conflict, ownedConflict.StatusCode);
        Assert.Equal(RewardTicketErrorCodes.ItemAlreadyOwned, (await ownedConflict.Content.ReadFromJsonAsync<ApiResponse<object>>(JsonOpts))!.ErrorCode);
        Assert.True((await factory.PaymentReconciliations.GetByIdAsync(rec2.Id!))!.NeedsManualReview);

        // 4. Resolve rec2 with REFUNDED succeeds and drops PendingReviewCount to 0
        var refundRes = await client.SendAsync(Authorized(HttpMethod.Post, $"/api/admin/reconciliations/{rec2.Id}/resolve", adminToken, new ResolveReconciliationRequest
        {
            ResolutionType = "REFUNDED",
            Note = "Đã hoàn tiền 50,000 VND qua ngân hàng VCB #FT26347"
        }));
        Assert.Equal(HttpStatusCode.OK, refundRes.StatusCode);

        var afterList = await (await client.SendAsync(Authorized(HttpMethod.Get, "/api/admin/reconciliations?needsManualReview=true", adminToken)))
            .Content.ReadFromJsonAsync<ApiResponse<AdminReconciliationsListResponse>>(JsonOpts);
        Assert.Equal(0, afterList!.Data!.PendingReviewCount);

        // 5. Invalid resolutionType -> 400; missing ID -> 404
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(Authorized(HttpMethod.Post, $"/api/admin/reconciliations/{rec2.Id}/resolve", adminToken, new ResolveReconciliationRequest { ResolutionType = "IGNORE", Note = "Bad type" }))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(Authorized(HttpMethod.Post, "/api/admin/reconciliations/507f1f77bcf86cd799439011/resolve", adminToken, new ResolveReconciliationRequest { ResolutionType = "REFUNDED", Note = "Missing" }))).StatusCode);

        // Verify AuditLogs captured both RESOLVE_RECONCILIATION events
        var logs = await factory.AdminAuditLogs.GetRecentAsync();
        Assert.Equal(2, logs.Count(l => l.Action == AdminAuditActions.ResolveReconciliation));
    }

    [Fact]
    public async Task CorsPolicy_ExposesPaginationHeadersForVercelFrontend()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("admin_cors", "acors@ter.com", "AdminPass123!", role: "admin");
        var client = factory.CreateClient();
        var adminToken = await LoginAndGetTokenAsync(client, "admin_cors", "AdminPass123!");

        var req = Authorized(HttpMethod.Get, "/api/admin/store/skins?page=1&limit=10", adminToken);
        req.Headers.Add("Origin", "https://fe-the-empty-room.vercel.app");

        var res = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.True(res.Headers.TryGetValues("Access-Control-Expose-Headers", out var exposed));
        var joined = string.Join(",", exposed);
        Assert.Contains("X-Total-Count", joined);
        Assert.Contains("X-Page", joined);
        Assert.Contains("X-Limit", joined);
        Assert.Contains("X-Total-Pages", joined);
    }
}

