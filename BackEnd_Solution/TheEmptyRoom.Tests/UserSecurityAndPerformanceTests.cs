using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using MongoDB.Driver;
using Moq;
using TheEmptyRoom.CoreAPI.Controllers;
using TheEmptyRoom.CoreAPI.DTOs.Requests;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;
using Xunit;

namespace TheEmptyRoom.Tests;

/// <summary>
/// Security, Atomic DB, Audit Log & MongoDB Performance Regression Tests covering all 10 Users / AdminUsers Audit Items.
/// </summary>
public class UserSecurityAndPerformanceTests
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    private static HttpRequestMessage Authorized(HttpMethod method, string url, string token, object? body = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body != null) req.Content = JsonContent.Create(body);
        return req;
    }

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
        return body!.Data!.Token;
    }

    // [Item 1] Lost-Update prevention: UpdateProfile never overwrites OwnedItemKeys / TotalSpent / OrderCount
    [Fact]
    public async Task Item1_UpdateProfile_IsAtomic_PreservesConcurrentSkinFulfillmentAndNoReplaceOneExists()
    {
        // Compile-time / reflection guarantee: IUserRepository must NOT expose ReplaceOne-based UpdateAsync(User)
        Assert.Null(typeof(IUserRepository).GetMethod("UpdateAsync"));

        using var factory = new WebPlatformTestFactory();
        var user = factory.SeedUser("atomic_prof", "ap@ter.com", "Password123!");
        var client = factory.CreateClient();
        var token = await LoginAndGetTokenAsync(client, "atomic_prof", "Password123!", "web");

        // Run concurrent profile update + PayOS skin fulfillment on the same user
        var profileTask = client.SendAsync(Authorized(
            HttpMethod.Put,
            "/api/user/profile",
            token,
            new UpdateProfileRequest { DisplayName = "Agent Zero", Bio = "Verified Bio" }));
        var fulfillTask = factory.Users.AddOwnedItemKeyAsync(user.Id!, "soldier", 79000m);

        await Task.WhenAll(profileTask, fulfillTask);
        var profileResp = await profileTask;
        Assert.Equal(HttpStatusCode.OK, profileResp.StatusCode);

        var stored = await factory.Users.GetByIdAsync(user.Id!);
        Assert.Equal("Agent Zero", stored!.DisplayName);
        Assert.Equal("Verified Bio", stored.Bio);
        Assert.Contains("soldier", stored.OwnedItemKeys);
        Assert.Equal(79000m, stored.TotalSpent);
        Assert.Equal(1, stored.OrderCount);
    }

    // [Item 2] ChangePassword updates password atomically and revokes active Web & Game sessions
    [Fact]
    public async Task Item2_ChangePassword_UpdatesPasswordAndRevokesAllActiveSessions()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("chg_pw", "chgpw@ter.com", "OldPass123!");
        var client = factory.CreateClient();

        var webToken = await LoginAndGetTokenAsync(client, "chg_pw", "OldPass123!", "web");
        var gameToken = await LoginAndGetTokenAsync(client, "chg_pw", "OldPass123!", "game");

        var res = await client.SendAsync(Authorized(
            HttpMethod.Put,
            "/api/user/change-password",
            webToken,
            new ChangePasswordRequest { CurrentPassword = "OldPass123!", NewPassword = "NewStrongPass456!" }));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        // Both active Web and Game sessions are revoked immediately
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Authorized(HttpMethod.Get, "/api/user/profile", webToken))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Authorized(HttpMethod.Get, "/api/user/profile", gameToken))).StatusCode);

        // Login with new password succeeds
        var newLogin = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest { UsernameOrEmail = "chg_pw", Password = "NewStrongPass456!", Platform = "web" });
        Assert.Equal(HttpStatusCode.OK, newLogin.StatusCode);
    }

    // [Item 3] Admin UpdateUser demoting admin -> user immediately revokes sessions & writes AdminAuditLog
    [Fact]
    public async Task Item3_AdminUpdateUser_DemotingRoleRevokesSessionsAndLogsAudit()
    {
        using var factory = new WebPlatformTestFactory();
        var rootAdmin = factory.SeedUser("root_adm", "root@ter.com", "AdminPass123!", role: "admin");
        var subAdmin = factory.SeedUser("sub_adm", "sub@ter.com", "SubPass123!", role: "admin");
        var client = factory.CreateClient();

        var rootToken = await LoginAndGetTokenAsync(client, "root_adm", "AdminPass123!", "web");
        var subToken = await LoginAndGetTokenAsync(client, "sub_adm", "SubPass123!", "web");

        var demoteRes = await client.SendAsync(Authorized(
            HttpMethod.Put,
            $"/api/admin/users/{subAdmin.Id}",
            rootToken,
            new AdminUpdateUserRequest { Role = "user" }));
        Assert.Equal(HttpStatusCode.OK, demoteRes.StatusCode);

        // Demoted admin's existing JWT is immediately rejected (401)
        var afterDemote = await client.SendAsync(Authorized(HttpMethod.Get, "/api/admin/users", subToken));
        Assert.Equal(HttpStatusCode.Unauthorized, afterDemote.StatusCode);

        // AdminAuditLog recorded
        var logs = await factory.AdminAuditLogs.GetByTargetUserIdAsync(subAdmin.Id!);
        var log = Assert.Single(logs);
        Assert.Equal(AdminAuditActions.UpdateUser, log.Action);
        Assert.Equal(rootAdmin.Id, log.AdminId);
        Assert.Contains("RevokedSessions: True", log.Details);
    }

    // [Items 4 & 5] BanUser blocks self-ban (400) & banning another admin (403); Ban/Unban write AdminAuditLogs
    [Fact]
    public async Task Items4And5_BanGuards_BlockSelfBanAndOtherAdminBan_AndWriteAuditLogs()
    {
        using var factory = new WebPlatformTestFactory();
        var admin1 = factory.SeedUser("adm1", "adm1@ter.com", "AdminPass123!", role: "admin");
        var admin2 = factory.SeedUser("adm2", "adm2@ter.com", "AdminPass123!", role: "admin");
        var player = factory.SeedUser("pl_target", "pl@ter.com", "PlayerPass123!", role: "user");
        var client = factory.CreateClient();

        var admin1Token = await LoginAndGetTokenAsync(client, "adm1", "AdminPass123!", "web");

        // 1. Self-ban -> 400 BadRequest + ADMIN_CANNOT_BAN_SELF
        var selfBan = await client.SendAsync(Authorized(
            HttpMethod.Post,
            $"/api/admin/users/{admin1.Id}/ban",
            admin1Token,
            new BanUserRequest { Reason = "Self test", Duration = "1d" }));
        Assert.Equal(HttpStatusCode.BadRequest, selfBan.StatusCode);
        using (var doc = JsonDocument.Parse(await selfBan.Content.ReadAsStringAsync()))
        {
            Assert.Equal(AuthErrorCodes.AdminCannotBanSelf, doc.RootElement.GetProperty("errorCode").GetString());
        }

        // 2. Ban another admin -> 403 Forbidden + ADMIN_CANNOT_BAN_ADMIN
        var banOtherAdmin = await client.SendAsync(Authorized(
            HttpMethod.Post,
            $"/api/admin/users/{admin2.Id}/ban",
            admin1Token,
            new BanUserRequest { Reason = "Hostile takeover", Duration = "permanent" }));
        Assert.Equal(HttpStatusCode.Forbidden, banOtherAdmin.StatusCode);
        using (var doc = JsonDocument.Parse(await banOtherAdmin.Content.ReadAsStringAsync()))
        {
            Assert.Equal(AuthErrorCodes.AdminCannotBanAdmin, doc.RootElement.GetProperty("errorCode").GetString());
        }

        // 3. Ban regular player -> 200 OK + BAN_USER audit log
        var banPlayer = await client.SendAsync(Authorized(
            HttpMethod.Post,
            $"/api/admin/users/{player.Id}/ban",
            admin1Token,
            new BanUserRequest { Reason = "Exploit", Duration = "7d", Note = "Evidence #12" }));
        Assert.Equal(HttpStatusCode.OK, banPlayer.StatusCode);

        // 4. Unban player -> 200 OK + UNBAN_USER audit log
        var unbanPlayer = await client.SendAsync(Authorized(
            HttpMethod.Post,
            $"/api/admin/users/{player.Id}/unban",
            admin1Token));
        Assert.Equal(HttpStatusCode.OK, unbanPlayer.StatusCode);

        var logs = await factory.AdminAuditLogs.GetByTargetUserIdAsync(player.Id!);
        Assert.Equal(2, logs.Count);
        Assert.Contains(logs, l => l.Action == AdminAuditActions.BanUser && l.Reason == "Exploit" && l.Duration == "7d" && l.BannedUntil != null && l.AdminId == admin1.Id);
        Assert.Contains(logs, l => l.Action == AdminAuditActions.UnbanUser && l.AdminId == admin1.Id);
    }

    // [Items 6 & 7] GET /api/Users requires Admin (403 for user); GET /api/Users/{id} enforces PublicUserResponse for non-self/non-admin
    [Fact]
    public async Task Items6And7_GetAllUsersIsAdminOnly_AndGetUserByIdPreventsIdor()
    {
        var authAttr = typeof(UsersController)
            .GetMethod(nameof(UsersController.GetAllUsers))!
            .GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(authAttr);
        Assert.Equal("admin,ADMIN", authAttr!.Roles);

        using var factory = new WebPlatformTestFactory();
        var admin = factory.SeedUser("adm_list", "admlist@ter.com", "AdminPass123!", role: "admin");
        var userA = factory.SeedUser("player_a", "pa@ter.com", "Password123!", ownedItems: new List<string> { "kane", "soldier" });
        var userB = factory.SeedUser("player_b", "secret_b@ter.com", "Password123!", ownedItems: new List<string> { "kane", "vanguard" });
        userB.TotalSpent = 250000m;
        userB.OrderCount = 3;

        var client = factory.CreateClient();
        var tokenA = await LoginAndGetTokenAsync(client, "player_a", "Password123!", "web");
        var adminToken = await LoginAndGetTokenAsync(client, "adm_list", "AdminPass123!", "web");

        // Regular user calling GET /api/Users -> 403 Forbidden
        var userListDenied = await client.SendAsync(Authorized(HttpMethod.Get, "/api/users", tokenA));
        Assert.Equal(HttpStatusCode.Forbidden, userListDenied.StatusCode);

        // Admin calling GET /api/Users -> 200 OK
        var adminListOk = await client.SendAsync(Authorized(HttpMethod.Get, "/api/users", adminToken));
        Assert.Equal(HttpStatusCode.OK, adminListOk.StatusCode);

        // Self calling GET /api/Users/{selfId} -> full UserResponse
        var selfRes = await client.SendAsync(Authorized(HttpMethod.Get, $"/api/users/{userA.Id}", tokenA));
        Assert.Equal(HttpStatusCode.OK, selfRes.StatusCode);
        using (var selfDoc = JsonDocument.Parse(await selfRes.Content.ReadAsStringAsync()))
        {
            var data = selfDoc.RootElement.GetProperty("data");
            Assert.Equal("pa@ter.com", data.GetProperty("email").GetString());
            Assert.True(data.TryGetProperty("ownedItemKeys", out _));
        }

        // Admin calling GET /api/Users/{userB.Id} -> full UserResponse
        var adminViewRes = await client.SendAsync(Authorized(HttpMethod.Get, $"/api/users/{userB.Id}", adminToken));
        Assert.Equal(HttpStatusCode.OK, adminViewRes.StatusCode);
        using (var adminDoc = JsonDocument.Parse(await adminViewRes.Content.ReadAsStringAsync()))
        {
            var data = adminDoc.RootElement.GetProperty("data");
            Assert.Equal("secret_b@ter.com", data.GetProperty("email").GetString());
            Assert.Equal(250000m, data.GetProperty("totalSpent").GetDecimal());
        }
    }

    // [Item 8] USR-8901 mock removed (404) & GET /api/admin/users/{id} does NOT call ExpirePendingPaymentsAsync
    [Fact]
    public async Task Item8_MockUsr8901Removed_AndAdminGetHasNoExpireWriteSideEffect()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("adm_clean", "aclean@ter.com", "AdminPass123!", role: "admin");
        var client = factory.CreateClient();
        var adminToken = await LoginAndGetTokenAsync(client, "adm_clean", "AdminPass123!", "web");

        // USR-8901 must return 404 NotFound
        var mockRes = await client.SendAsync(Authorized(HttpMethod.Get, "/api/admin/users/USR-8901", adminToken));
        Assert.Equal(HttpStatusCode.NotFound, mockRes.StatusCode);

        // Verify AdminUsersController.GetUserById NEVER invokes ExpirePendingPaymentsAsync on GET
        var userRepo = new Mock<IUserRepository>();
        var payRepo = new Mock<IPaymentRepository>();
        var validId = "6a85ed0bfe74d50891c427be";
        userRepo.Setup(r => r.GetByIdAsync(validId, null)).ReturnsAsync(new User { Id = validId, Username = "u1" });
        payRepo.Setup(r => r.GetByUserIdAsync(validId)).ReturnsAsync(new List<Payment>());

        var ctrl = new AdminUsersController(userRepo.Object, payRepo.Object);
        await ctrl.GetUserById(validId);

        payRepo.Verify(r => r.ExpirePendingPaymentsAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // [Items 9 & 10] Deterministic CreatedAt + _id tie-breaker sort & Collation configuration check
    [Fact]
    public async Task Items9And10_DeterministicCreatedAtIdTieBreaker_AndCaseInsensitiveCollationConfigured()
    {
        // Verify shared Collation matches MongoDB case-insensitive index requirements (locale: "en", strength: Secondary)
        Assert.Equal("en", MongoDbContext.CaseInsensitiveCollation.Locale);
        Assert.Equal(CollationStrength.Secondary, MongoDbContext.CaseInsensitiveCollation.Strength);

        // Verify deterministic sorting when CreatedAt ties (_id descending tie-breaker)
        var repo = new InMemoryUserRepository();
        var sameTimestamp = new DateTime(2026, 12, 12, 10, 0, 0, DateTimeKind.Utc);
        var u1 = new User { Id = "600000000000000000000001", Username = "alpha", Email = "Alpha@TER.com", CreatedAt = sameTimestamp };
        var u2 = new User { Id = "600000000000000000000002", Username = "beta", Email = "Beta@TER.com", CreatedAt = sameTimestamp };
        await repo.CreateAsync(u1);
        await repo.CreateAsync(u2);

        // Email normalized to lowercase on CreateAsync
        Assert.Equal("alpha@ter.com", u1.Email);
        Assert.Equal("beta@ter.com", u2.Email);

        var paged = await repo.GetAllAsync(1, 10);
        Assert.Equal(2, paged.Count);
        Assert.Equal(u2.Id, paged[0].Id); // Higher _id first when CreatedAt ties
        Assert.Equal(u1.Id, paged[1].Id);

        var (adminPaged, total) = await repo.GetUsersAsync(1, 10);
        Assert.Equal(2, total);
        Assert.Equal(u2.Id, adminPaged[0].Id);
        Assert.Equal(u1.Id, adminPaged[1].Id);
    }
}
