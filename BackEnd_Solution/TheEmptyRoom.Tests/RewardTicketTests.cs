using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using TheEmptyRoom.CoreAPI.DTOs.Requests;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.Infrastructure.Models;
using TheEmptyRoom.Infrastructure.Services;
using Xunit;

namespace TheEmptyRoom.Tests;

/// <summary>
/// Comprehensive Unit, Integration, Concurrency (Race Condition), and Security tests for the Reward Ticket module.
/// </summary>
public class RewardTicketTests
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };
    private static readonly Regex TicketCodeRegex = new(@"^[ABCDEFGHJKMNPQRSTUVWXYZ23456789]{4}-[ABCDEFGHJKMNPQRSTUVWXYZ23456789]{4}$", RegexOptions.Compiled);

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
    public void CsprngCodeGenerator_ProducesReadableFormatWithoutAmbiguousCharacters()
    {
        var generated = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < 200; i++)
        {
            var code = RewardTicketService.GenerateTicketCode();
            Assert.Matches(TicketCodeRegex, code);
            Assert.DoesNotContain('0', code);
            Assert.DoesNotContain('O', code);
            Assert.DoesNotContain('1', code);
            Assert.DoesNotContain('I', code);
            Assert.DoesNotContain('L', code);
            generated.Add(code);
        }

        Assert.Equal(200, generated.Count);
    }

    [Fact]
    public async Task AdminGenerateAndListAndRevoke_EnforcesValidationAuditLogSummaryAndAuth()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("admin_tk", "atk@ter.com", "AdminPass123!", role: "admin");
        factory.SeedUser("player_tk", "ptk@ter.com", "Password123!", role: "user");
        factory.SeedSkin("aria", "Aria", price: 79000m, status: "active");

        var client = factory.CreateClient();
        var adminToken = await LoginAndGetTokenAsync(client, "admin_tk", "AdminPass123!");
        var playerToken = await LoginAndGetTokenAsync(client, "player_tk", "Password123!");

        // 1. Authorization guards: unauthenticated -> 401, non-admin -> 403
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/admin/tickets/generate", new GenerateTicketsRequest { Quantity = 5 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Authorized(HttpMethod.Post, "/api/admin/tickets/generate", playerToken, new GenerateTicketsRequest { Quantity = 5 }))).StatusCode);

        // 2. Validation guards: quantity 0 / 501 -> 400
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(Authorized(HttpMethod.Post, "/api/admin/tickets/generate", adminToken, new GenerateTicketsRequest { Quantity = 0 }))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(Authorized(HttpMethod.Post, "/api/admin/tickets/generate", adminToken, new GenerateTicketsRequest { Quantity = 501 }))).StatusCode);

        // 3. Valid generation of 3 universal tickets -> 201 Created, persisted immediately as AVAILABLE, AuditLog recorded
        var genRes = await client.SendAsync(Authorized(HttpMethod.Post, "/api/admin/tickets/generate", adminToken, new GenerateTicketsRequest
        {
            Quantity = 3,
            Note = "Launch [Batch 1]"
        }));
        Assert.Equal(HttpStatusCode.Created, genRes.StatusCode);
        var genBody = await genRes.Content.ReadFromJsonAsync<ApiResponse<GenerateTicketsResponse>>(JsonOpts);
        Assert.Equal(3, genBody!.Data!.Quantity);
        Assert.Equal(3, genBody.Data.Codes.Count);
        Assert.All(genBody.Data.Codes, c => Assert.Matches(TicketCodeRegex, c));

        // 4. Admin list + summary + Regex.Escape safe search
        var listRes = await client.SendAsync(Authorized(HttpMethod.Get, "/api/admin/tickets?status=AVAILABLE&page=1&limit=10", adminToken));
        Assert.Equal(HttpStatusCode.OK, listRes.StatusCode);
        var listBody = await listRes.Content.ReadFromJsonAsync<ApiResponse<AdminTicketsListResponse>>(JsonOpts);
        Assert.Equal(3, listBody!.Data!.TotalItems);
        Assert.Equal(3, listBody.Data.Summary.Available);
        Assert.Equal(3, listBody.Data.Summary.Total);

        var regexSafeRes = await client.SendAsync(Authorized(HttpMethod.Get, "/api/admin/tickets?search=[invalid-regex(", adminToken));
        Assert.Equal(HttpStatusCode.OK, regexSafeRes.StatusCode);

        // 5. Revoke an AVAILABLE ticket -> 200 OK (records RevokedByAdminId & RevokedAt); revoking again -> 409 TICKET_ALREADY_TERMINAL; unknown ID -> 404
        var firstTicketId = listBody.Data.Items[0].Id;
        var revokeOk = await client.SendAsync(Authorized(HttpMethod.Patch, $"/api/admin/tickets/{firstTicketId}/revoke", adminToken));
        Assert.Equal(HttpStatusCode.OK, revokeOk.StatusCode);
        var revokeOkBody = await revokeOk.Content.ReadFromJsonAsync<ApiResponse<AdminTicketItemResponse>>(JsonOpts);
        Assert.Equal(RewardTicketStatus.Revoked, revokeOkBody!.Data!.Status);
        Assert.False(string.IsNullOrWhiteSpace(revokeOkBody.Data.RevokedByAdminId));
        Assert.NotNull(revokeOkBody.Data.RevokedAt);

        var revokeAgain = await client.SendAsync(Authorized(HttpMethod.Patch, $"/api/admin/tickets/{firstTicketId}/revoke", adminToken));
        Assert.Equal(HttpStatusCode.Conflict, revokeAgain.StatusCode);
        var revokeAgainBody = await revokeAgain.Content.ReadFromJsonAsync<ApiResponse<object>>(JsonOpts);
        Assert.Equal(RewardTicketErrorCodes.TicketAlreadyTerminal, revokeAgainBody!.ErrorCode);

        var revokeMissing = await client.SendAsync(Authorized(HttpMethod.Patch, "/api/admin/tickets/507f1f77bcf86cd799439011/revoke", adminToken));
        Assert.Equal(HttpStatusCode.NotFound, revokeMissing.StatusCode);

        // Verify AuditLogs written for GENERATE_TICKETS & REVOKE_TICKET
        var logs = await factory.AdminAuditLogs.GetRecentAsync();
        Assert.Contains(logs, l => l.Action == AdminAuditActions.GenerateTickets);
        Assert.Contains(logs, l => l.Action == AdminAuditActions.RevokeTicket && l.TargetUserId == firstTicketId);
    }

    [Fact]
    public async Task EndToEndClaimMyKeyAndRedeem_GrantsFreeSkinWithoutTouchingRevenueOrOrderCount_AndPreservesRedeemedTicket()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("admin_e2e", "ae2e@ter.com", "AdminPass123!", role: "admin");
        var player = factory.SeedUser("hero_e2e", "he2e@ter.com", "Password123!");
        var ariaSkin = factory.SeedSkin("aria", "Aria", price: 99000m, status: "active");
        factory.SeedSkin("hidden_boss", "Hidden Boss", price: 99000m, status: "hidden");

        var client = factory.CreateClient();
        var adminToken = await LoginAndGetTokenAsync(client, "admin_e2e", "AdminPass123!");
        var playerToken = await LoginAndGetTokenAsync(client, "hero_e2e", "Password123!");

        // Unauthenticated calls to /api/tickets/* rejected with 401
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/api/tickets/claim", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/tickets/my-key")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/tickets/redeem", new RedeemTicketRequest { Code = "ABCD-EFGH", ItemKey = "aria" })).StatusCode);

        // Before any keys exist: my-key -> NO_KEY, claim -> OUT_OF_STOCK
        var myKeyEmpty = await (await client.SendAsync(Authorized(HttpMethod.Get, "/api/tickets/my-key", playerToken)))
            .Content.ReadFromJsonAsync<ApiResponse<MyTicketKeyResponse>>(JsonOpts);
        Assert.False(myKeyEmpty!.Data!.HasKey);
        Assert.Equal("NO_KEY", myKeyEmpty.Data.Status);

        var outOfStock = await (await client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/claim", playerToken)))
            .Content.ReadFromJsonAsync<ApiResponse<ClaimTicketResponse>>(JsonOpts);
        Assert.Equal("OUT_OF_STOCK", outOfStock!.Data!.Status);
        Assert.Null(outOfStock.Data.Code);

        // Admin generates 2 wildcard tickets (FIFO order)
        var genBody = await (await client.SendAsync(Authorized(HttpMethod.Post, "/api/admin/tickets/generate", adminToken, new GenerateTicketsRequest { Quantity = 2 })))
            .Content.ReadFromJsonAsync<ApiResponse<GenerateTicketsResponse>>(JsonOpts);
        var firstCode = genBody!.Data!.Codes[0];

        // Claim #1 -> CLAIMED (oldest FIFO ticket)
        var claim1 = await (await client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/claim", playerToken)))
            .Content.ReadFromJsonAsync<ApiResponse<ClaimTicketResponse>>(JsonOpts);
        Assert.Equal("CLAIMED", claim1!.Data!.Status);
        Assert.Equal(firstCode, claim1.Data.Code);

        // Claim #2 by same user -> HAS_UNUSED_KEY with the exact same code
        var claim2 = await (await client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/claim", playerToken)))
            .Content.ReadFromJsonAsync<ApiResponse<ClaimTicketResponse>>(JsonOpts);
        Assert.Equal("HAS_UNUSED_KEY", claim2!.Data!.Status);
        Assert.Equal(firstCode, claim2.Data.Code);

        // GET /api/tickets/my-key -> HasKey = true, same code
        var myKeyActive = await (await client.SendAsync(Authorized(HttpMethod.Get, "/api/tickets/my-key", playerToken)))
            .Content.ReadFromJsonAsync<ApiResponse<MyTicketKeyResponse>>(JsonOpts);
        Assert.True(myKeyActive!.Data!.HasKey);
        Assert.Equal("HAS_UNUSED_KEY", myKeyActive.Data.Status);
        Assert.Equal(firstCode, myKeyActive.Data.Code);

        // Guard: attempting to redeem for hidden skin or "kane" fails WITHOUT consuming ticket
        var hiddenRedeem = await client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/redeem", playerToken, new RedeemTicketRequest { Code = firstCode, ItemKey = "hidden_boss" }));
        Assert.Equal(HttpStatusCode.BadRequest, hiddenRedeem.StatusCode);
        Assert.Equal(RewardTicketErrorCodes.SkinNotAvailable, (await hiddenRedeem.Content.ReadFromJsonAsync<ApiResponse<object>>(JsonOpts))!.ErrorCode);

        var kaneRedeem = await client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/redeem", playerToken, new RedeemTicketRequest { Code = firstCode, ItemKey = "kane" }));
        Assert.Equal(HttpStatusCode.BadRequest, kaneRedeem.StatusCode);

        // Ticket is still CLAIMED after failed attempts
        Assert.Equal(RewardTicketStatus.Claimed, (await factory.RewardTickets.GetByCodeAsync(firstCode))!.Status);

        // Happy-path redeem (lowercase input normalized cleanly)
        var redeemRes = await client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/redeem", playerToken, new RedeemTicketRequest
        {
            Code = $"  {firstCode.ToLowerInvariant()}  ",
            ItemKey = "  ARIA "
        }));
        Assert.Equal(HttpStatusCode.OK, redeemRes.StatusCode);
        var redeemBody = await redeemRes.Content.ReadFromJsonAsync<ApiResponse<RedeemTicketResponse>>(JsonOpts);
        Assert.Equal(firstCode, redeemBody!.Data!.Code);
        Assert.Equal("aria", redeemBody.Data.ItemKey);
        Assert.Contains("aria", redeemBody.Data.OwnedItemKeys);

        // CRITICAL financial invariant: TotalSpent, OrderCount, Skin.SalesCount, Skin.Revenue MUST remain 0!
        var storedUser = await factory.Users.GetByIdAsync(player.Id!);
        var storedSkin = await factory.Skins.GetByIdAsync(ariaSkin.Id!);
        Assert.Contains("aria", storedUser!.OwnedItemKeys);
        Assert.Equal(0m, storedUser.TotalSpent);
        Assert.Equal(0, storedUser.OrderCount);
        Assert.Equal(0, storedSkin!.SalesCount);
        Assert.Equal(0m, storedSkin.Revenue);

        // Ticket is NEVER deleted: remains in DB as REDEEMED with full audit trail
        var redeemedTicket = await factory.RewardTickets.GetByCodeAsync(firstCode);
        Assert.NotNull(redeemedTicket);
        Assert.Equal(RewardTicketStatus.Redeemed, redeemedTicket!.Status);
        Assert.Equal(player.Id, redeemedTicket.RedeemedByUserId);
        Assert.Equal("hero_e2e", redeemedTicket.RedeemedByUsername);
        Assert.Equal("aria", redeemedTicket.RedeemedItemKey);
        Assert.NotNull(redeemedTicket.RedeemedAt);

        // GET /api/tickets/my-key now returns NO_KEY
        var myKeyAfter = await (await client.SendAsync(Authorized(HttpMethod.Get, "/api/tickets/my-key", playerToken)))
            .Content.ReadFromJsonAsync<ApiResponse<MyTicketKeyResponse>>(JsonOpts);
        Assert.False(myKeyAfter!.Data!.HasKey);
        Assert.Equal("NO_KEY", myKeyAfter.Data.Status);

        // Reusing the same code returns 409 TICKET_ALREADY_USED
        var reuseRes = await client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/redeem", playerToken, new RedeemTicketRequest { Code = firstCode, ItemKey = "aria" }));
        Assert.Equal(HttpStatusCode.Conflict, reuseRes.StatusCode);
        Assert.Equal(RewardTicketErrorCodes.TicketAlreadyUsed, (await reuseRes.Content.ReadFromJsonAsync<ApiResponse<object>>(JsonOpts))!.ErrorCode);
    }

    [Fact]
    public async Task UniversalTicket_AllowsRedeemingAnyActiveSkin_AndEnforcesOwnedRevokedAndMissingGuards()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("admin_g", "ag@ter.com", "AdminPass123!", role: "admin");
        var owner = factory.SeedUser("owner_g", "og@ter.com", "Password123!", ownedItems: new List<string> { "kane", "aria" });
        var freshPlayer = factory.SeedUser("fresh_g", "fg@ter.com", "Password123!");
        factory.SeedSkin("aria", "Aria", price: 50000m, status: "active");
        factory.SeedSkin("soldier", "Soldier", price: 60000m, status: "active");
        factory.SeedSkin("viper", "Viper", price: 70000m, status: "active");

        var client = factory.CreateClient();
        var adminToken = await LoginAndGetTokenAsync(client, "admin_g", "AdminPass123!");
        var ownerToken = await LoginAndGetTokenAsync(client, "owner_g", "Password123!");
        var freshToken = await LoginAndGetTokenAsync(client, "fresh_g", "Password123!");

        // Generate 3 universal tickets in a single batch (no targetItemKey)
        var genBody = await (await client.SendAsync(Authorized(HttpMethod.Post, "/api/admin/tickets/generate", adminToken, new GenerateTicketsRequest
        {
            Quantity = 3,
            Note = "Universal Pool"
        }))).Content.ReadFromJsonAsync<ApiResponse<GenerateTicketsResponse>>(JsonOpts);
        var code1 = genBody!.Data!.Codes[0];
        var code2 = genBody.Data.Codes[1];
        var code3 = genBody.Data.Codes[2];

        // 1. Missing itemKey -> 400 BadRequest (ticket untouched)
        var missingItem = await client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/redeem", ownerToken, new RedeemTicketRequest { Code = code1, ItemKey = "" }));
        Assert.Equal(HttpStatusCode.BadRequest, missingItem.StatusCode);
        Assert.Equal(RewardTicketStatus.Available, (await factory.RewardTickets.GetByCodeAsync(code1))!.Status);

        // 2. Already owned item ("aria") -> 409 ITEM_ALREADY_OWNED and ticket MUST NOT be consumed!
        var ownedRes = await client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/redeem", ownerToken, new RedeemTicketRequest { Code = code1, ItemKey = "aria" }));
        Assert.Equal(HttpStatusCode.Conflict, ownedRes.StatusCode);
        Assert.Equal(RewardTicketErrorCodes.ItemAlreadyOwned, (await ownedRes.Content.ReadFromJsonAsync<ApiResponse<object>>(JsonOpts))!.ErrorCode);
        Assert.Equal(RewardTicketStatus.Available, (await factory.RewardTickets.GetByCodeAsync(code1))!.Status);

        // 3. Same universal ticket code1 can be used by owner_g to pick "soldier", while code2 can be used by fresh_g to pick "viper"
        var redeemSoldier = await client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/redeem", ownerToken, new RedeemTicketRequest { Code = code1, ItemKey = "soldier" }));
        Assert.Equal(HttpStatusCode.OK, redeemSoldier.StatusCode);
        Assert.Contains("soldier", (await factory.Users.GetByIdAsync(owner.Id!))!.OwnedItemKeys);
        Assert.Equal("soldier", (await factory.RewardTickets.GetByCodeAsync(code1))!.RedeemedItemKey);

        var redeemViper = await client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/redeem", freshToken, new RedeemTicketRequest { Code = code2, ItemKey = "viper" }));
        Assert.Equal(HttpStatusCode.OK, redeemViper.StatusCode);
        Assert.Contains("viper", (await factory.Users.GetByIdAsync(freshPlayer.Id!))!.OwnedItemKeys);
        Assert.Equal("viper", (await factory.RewardTickets.GetByCodeAsync(code2))!.RedeemedItemKey);

        // 4. Revoked ticket -> 400 TICKET_REVOKED
        var ticket3 = await factory.RewardTickets.GetByCodeAsync(code3);
        await client.SendAsync(Authorized(HttpMethod.Patch, $"/api/admin/tickets/{ticket3!.Id}/revoke", adminToken));
        var revokedRes = await client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/redeem", freshToken, new RedeemTicketRequest { Code = code3, ItemKey = "aria" }));
        Assert.Equal(HttpStatusCode.BadRequest, revokedRes.StatusCode);
        Assert.Equal(RewardTicketErrorCodes.TicketRevoked, (await revokedRes.Content.ReadFromJsonAsync<ApiResponse<object>>(JsonOpts))!.ErrorCode);

        // 5. Non-existent ticket -> 404 TICKET_NOT_FOUND
        var missingRes = await client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/redeem", ownerToken, new RedeemTicketRequest { Code = "ZZZZ-ZZZZ", ItemKey = "viper" }));
        Assert.Equal(HttpStatusCode.NotFound, missingRes.StatusCode);
        Assert.Equal(RewardTicketErrorCodes.TicketNotFound, (await missingRes.Content.ReadFromJsonAsync<ApiResponse<object>>(JsonOpts))!.ErrorCode);
    }

    [Fact]
    public async Task LegacyMongoDocumentWithTargetItemKeyAndTicketType_DeserializesAndRedeemsForAnyActiveSkin()
    {
        var legacyDoc = new BsonDocument
        {
            { "_id", ObjectId.GenerateNewId() },
            { "code", "ABCD-2345" },
            { "status", RewardTicketStatus.Available },
            { "targetItemKey", "aria" },
            { "ticketType", "FIXED_SKIN" },
            { "createdByAdminId", "legacy_admin" },
            { "createdAt", DateTime.UtcNow }
        };

        // Must deserialize without error thanks to [BsonIgnoreExtraElements]
        var ticket = BsonSerializer.Deserialize<RewardTicket>(legacyDoc);
        Assert.Equal("ABCD-2345", ticket.Code);
        Assert.Equal(RewardTicketStatus.Available, ticket.Status);

        // Legacy ticket can now be redeemed for ANY active skin (e.g., "soldier", NOT restricted to old "aria")
        var ticketRepo = new InMemoryRewardTicketRepository();
        var userRepo = new InMemoryUserRepository();
        var skinRepo = new InMemorySkinRepository();
        var payRepo = new InMemoryPaymentRepository();
        var txRunner = new InMemoryMongoTransactionRunner(payRepo, userRepo, skinRepo, ticketRepo);

        await ticketRepo.InsertAsync(ticket);
        var user = await userRepo.CreateAsync(new User
        {
            Username = "legacy_user",
            Email = "legacy@ter.com",
            Password = "hash",
            Status = "ACTIVE",
            IsEmailVerified = true,
            OwnedItemKeys = new List<string> { "kane" }
        });
        await skinRepo.CreateAsync(new Skin
        {
            ItemKey = "soldier",
            Name = "Soldier",
            Price = 50000m,
            Status = "active",
            ImageUrl = "https://cdn.ter.com/soldier.png",
            ImageUrls = new List<string> { "https://cdn.ter.com/soldier.png" }
        });

        var service = new RewardTicketService(ticketRepo, userRepo, skinRepo, txRunner, NullLogger<RewardTicketService>.Instance);
        var result = await service.RedeemTicketAsync(user.Id!, user.Username, "ABCD-2345", "soldier");

        Assert.Equal("soldier", result.ItemKey);
        Assert.Contains("soldier", result.OwnedItemKeys);
    }

    // [Race Condition 1] 20 concurrent users racing for the LAST available ticket -> exact 1 CLAIMED, 19 OUT_OF_STOCK
    [Fact]
    public async Task RaceCondition_TwentyUsersClaimLastTicket_ExactlyOneWins()
    {
        var ticketRepo = new InMemoryRewardTicketRepository();
        var userRepo = new InMemoryUserRepository();
        var skinRepo = new InMemorySkinRepository();
        var payRepo = new InMemoryPaymentRepository();
        var txRunner = new InMemoryMongoTransactionRunner(payRepo, userRepo, skinRepo, ticketRepo);

        var service = new RewardTicketService(ticketRepo, userRepo, skinRepo, txRunner, NullLogger<RewardTicketService>.Instance);
        await service.GenerateTicketsAsync("admin1", "admin", quantity: 1, note: "Last Ticket");

        var tasks = Enumerable.Range(1, 20)
            .Select(i => Task.Run(() => service.ClaimTicketAsync($"user_{i}", $"player_{i}")))
            .ToArray();
        var results = await Task.WhenAll(tasks);

        Assert.Equal(1, results.Count(r => r.Status == "CLAIMED" && !string.IsNullOrEmpty(r.Code)));
        Assert.Equal(19, results.Count(r => r.Status == "OUT_OF_STOCK" && r.Code == null));
    }

    // [Race Condition 2] 1 user spamming 10 concurrent claim requests when 10 tickets exist -> receives ONLY 1 ticket, zero 500s
    [Fact]
    public async Task RaceCondition_SingleUserSpamsConcurrentClaims_ReceivesAtMostOneKeyAndZeroErrors()
    {
        var ticketRepo = new InMemoryRewardTicketRepository();
        var userRepo = new InMemoryUserRepository();
        var skinRepo = new InMemorySkinRepository();
        var payRepo = new InMemoryPaymentRepository();
        var txRunner = new InMemoryMongoTransactionRunner(payRepo, userRepo, skinRepo, ticketRepo);

        var service = new RewardTicketService(ticketRepo, userRepo, skinRepo, txRunner, NullLogger<RewardTicketService>.Instance);
        await service.GenerateTicketsAsync("admin1", "admin", quantity: 10, note: "Spam Pool");

        var tasks = Enumerable.Range(1, 10)
            .Select(_ => Task.Run(() => service.ClaimTicketAsync("spammer_1", "spammer")))
            .ToArray();
        var results = await Task.WhenAll(tasks);

        // Every response returns the exact same single ticket code (1 CLAIMED + 9 HAS_UNUSED_KEY)
        var distinctCodes = results.Select(r => r.Code).Distinct().ToList();
        Assert.Single(distinctCodes);
        Assert.NotNull(distinctCodes[0]);

        var summary = await ticketRepo.GetStatusSummaryAsync();
        Assert.Equal(1, summary.Claimed);
        Assert.Equal(9, summary.Available);
    }

    // [Race Condition 3] 2 different users concurrently redeeming the exact same code -> exact 1 succeeds, 1 gets 409 TICKET_ALREADY_USED
    [Fact]
    public async Task RaceCondition_TwoUsersRedeemSameCodeConcurrently_ExactlyOneSucceeds()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("admin_rc", "arc@ter.com", "AdminPass123!", role: "admin");
        var u1 = factory.SeedUser("racer_1", "r1@ter.com", "Password123!");
        var u2 = factory.SeedUser("racer_2", "r2@ter.com", "Password123!");
        factory.SeedSkin("vanguard", "Vanguard", price: 80000m, status: "active");

        var client = factory.CreateClient();
        var adminToken = await LoginAndGetTokenAsync(client, "admin_rc", "AdminPass123!");
        var t1 = await LoginAndGetTokenAsync(client, "racer_1", "Password123!");
        var t2 = await LoginAndGetTokenAsync(client, "racer_2", "Password123!");

        var genBody = await (await client.SendAsync(Authorized(HttpMethod.Post, "/api/admin/tickets/generate", adminToken, new GenerateTicketsRequest { Quantity = 1 })))
            .Content.ReadFromJsonAsync<ApiResponse<GenerateTicketsResponse>>(JsonOpts);
        var sharedCode = genBody!.Data!.Codes[0];

        var task1 = client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/redeem", t1, new RedeemTicketRequest { Code = sharedCode, ItemKey = "vanguard" }));
        var task2 = client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/redeem", t2, new RedeemTicketRequest { Code = sharedCode, ItemKey = "vanguard" }));

        var responses = await Task.WhenAll(task1, task2);
        var statusCodes = responses.Select(r => r.StatusCode).ToList();

        Assert.Equal(1, statusCodes.Count(s => s == HttpStatusCode.OK));
        Assert.Equal(1, statusCodes.Count(s => s == HttpStatusCode.Conflict));

        // Verify exactly ONE user received "vanguard" and revenue/spend remained 0
        var stored1 = await factory.Users.GetByIdAsync(u1.Id!);
        var stored2 = await factory.Users.GetByIdAsync(u2.Id!);
        var winners = new[] { stored1!, stored2! }.Count(u => u.OwnedItemKeys.Contains("vanguard"));
        Assert.Equal(1, winners);
        Assert.Equal(0m, stored1!.TotalSpent + stored2!.TotalSpent);
        Assert.Equal(0, stored1.OrderCount + stored2.OrderCount);
    }

    [Fact]
    public async Task TicketRateLimiter_RejectsBurstExceeding10RequestsPerMinuteWith429()
    {
        using var factory = new WebPlatformTestFactory();
        factory.SeedUser("burst_user", "bu@ter.com", "Password123!");
        var client = factory.CreateClient();
        var token = await LoginAndGetTokenAsync(client, "burst_user", "Password123!");

        HttpStatusCode? eleventhStatus = null;
        for (var i = 0; i < 11; i++)
        {
            var res = await client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/claim", token));
            if (i < 10)
                Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            else
                eleventhStatus = res.StatusCode;
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, eleventhStatus);
    }

    [Fact]
    public async Task AdminBulkRevokeTickets_HandlesMixedStatusesDuplicatesLimitsAndAuditLog()
    {
        using var factory = new WebPlatformTestFactory();
        var admin = factory.SeedUser("admin_bulk", "abulk@ter.com", "AdminPass123!", role: "admin");
        var p1 = factory.SeedUser("p_bulk_1", "pb1@ter.com", "Password123!");
        var p2 = factory.SeedUser("p_bulk_2", "pb2@ter.com", "Password123!");
        factory.SeedSkin("aria", "Aria", price: 50000m, status: "active");

        var client = factory.CreateClient();
        var adminToken = await LoginAndGetTokenAsync(client, admin.Username, "AdminPass123!");
        var p1Token = await LoginAndGetTokenAsync(client, p1.Username, "Password123!");
        var p2Token = await LoginAndGetTokenAsync(client, p2.Username, "Password123!");

        // Auth guards: 401 anonymous, 403 non-admin
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/admin/tickets/revoke-bulk", new BulkRevokeTicketsRequest { TicketIds = new List<string> { "507f1f77bcf86cd799439011" } })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Authorized(HttpMethod.Post, "/api/admin/tickets/revoke-bulk", p1Token, new BulkRevokeTicketsRequest { TicketIds = new List<string> { "507f1f77bcf86cd799439011" } }))).StatusCode);

        // Validation guards: empty list & >500 IDs -> 400 TICKET_INVALID_IDS
        var emptyRes = await client.SendAsync(Authorized(HttpMethod.Post, "/api/admin/tickets/revoke-bulk", adminToken, new BulkRevokeTicketsRequest { TicketIds = new List<string>() }));
        Assert.Equal(HttpStatusCode.BadRequest, emptyRes.StatusCode);
        Assert.Equal(RewardTicketErrorCodes.InvalidTicketIds, (await emptyRes.Content.ReadFromJsonAsync<ApiResponse<object>>(JsonOpts))!.ErrorCode);

        var overLimitIds = Enumerable.Range(0, 501).Select(_ => ObjectId.GenerateNewId().ToString()).ToList();
        var overLimitRes = await client.SendAsync(Authorized(HttpMethod.Post, "/api/admin/tickets/revoke-bulk", adminToken, new BulkRevokeTicketsRequest { TicketIds = overLimitIds }));
        Assert.Equal(HttpStatusCode.BadRequest, overLimitRes.StatusCode);
        Assert.Equal(RewardTicketErrorCodes.InvalidTicketIds, (await overLimitRes.Content.ReadFromJsonAsync<ApiResponse<object>>(JsonOpts))!.ErrorCode);

        // Generate 4 tickets -> create 1 REDEEMED, 1 CLAIMED, 1 REVOKED, 1 AVAILABLE
        var genBody = await (await client.SendAsync(Authorized(HttpMethod.Post, "/api/admin/tickets/generate", adminToken, new GenerateTicketsRequest { Quantity = 4, Note = "Mixed Bulk" })))
            .Content.ReadFromJsonAsync<ApiResponse<GenerateTicketsResponse>>(JsonOpts);
        var codes = genBody!.Data!.Codes;

        // Ticket 0: CLAIMED by p1 then REDEEMED for "aria"
        var t0 = await factory.RewardTickets.GetByCodeAsync(codes[0]);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/redeem", p1Token, new RedeemTicketRequest { Code = codes[0], ItemKey = "aria" }))).StatusCode);

        // Ticket 1: CLAIMED by p2 (still unused)
        var claimRes = await (await client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/claim", p2Token)))
            .Content.ReadFromJsonAsync<ApiResponse<ClaimTicketResponse>>(JsonOpts);
        var tClaimed = await factory.RewardTickets.GetByCodeAsync(claimRes!.Data!.Code!);

        // Pick one remaining AVAILABLE ticket to pre-revoke, leave the other AVAILABLE
        var allTickets = (await factory.RewardTickets.GetPagedAsync(null, null, 1, 20)).Items;
        var availableTickets = allTickets.Where(t => t.Status == RewardTicketStatus.Available).ToList();
        Assert.Equal(2, availableTickets.Count);
        var tAlreadyRevoked = availableTickets[0];
        var tAvailable = availableTickets[1];
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Authorized(HttpMethod.Patch, $"/api/admin/tickets/{tAlreadyRevoked.Id}/revoke", adminToken))).StatusCode);

        var missingId = ObjectId.GenerateNewId().ToString();

        // Bulk revoke with duplicate IDs + mixed statuses + missing ID
        var bulkRes = await client.SendAsync(Authorized(HttpMethod.Post, "/api/admin/tickets/revoke-bulk", adminToken, new BulkRevokeTicketsRequest
        {
            TicketIds = new List<string>
            {
                tAvailable.Id!,
                tAvailable.Id!, // duplicate -> must be deduplicated
                tClaimed!.Id!,
                t0!.Id!,        // REDEEMED -> must NEVER be modified
                tAlreadyRevoked.Id!, // already REVOKED -> skipped
                missingId       // not found -> skipped
            },
            Reason = "Thu hồi sự kiện test"
        }));

        Assert.Equal(HttpStatusCode.OK, bulkRes.StatusCode);
        var bulkBody = await bulkRes.Content.ReadFromJsonAsync<ApiResponse<BulkRevokeTicketsResponse>>(JsonOpts);
        Assert.NotNull(bulkBody?.Data);
        Assert.Equal(5, bulkBody!.Data!.RequestedCount);
        Assert.Equal(2, bulkBody.Data.RevokedCount);
        Assert.Equal(3, bulkBody.Data.SkippedCount);
        Assert.Equal(1, bulkBody.Data.SkippedRedeemedCount);
        Assert.Equal(1, bulkBody.Data.SkippedAlreadyRevokedCount);
        Assert.Equal(1, bulkBody.Data.NotFoundCount);

        // Verify AVAILABLE & CLAIMED are now REVOKED with metadata, while REDEEMED is completely untouched!
        var dbAvail = await factory.RewardTickets.GetByIdAsync(tAvailable.Id!);
        var dbClaimed = await factory.RewardTickets.GetByIdAsync(tClaimed.Id!);
        var dbRedeemed = await factory.RewardTickets.GetByIdAsync(t0.Id!);

        Assert.Equal(RewardTicketStatus.Revoked, dbAvail!.Status);
        Assert.Equal(admin.Id, dbAvail.RevokedByAdminId);
        Assert.Equal("Thu hồi sự kiện test", dbAvail.RevokeReason);
        Assert.NotNull(dbAvail.RevokedAt);

        Assert.Equal(RewardTicketStatus.Revoked, dbClaimed!.Status);
        Assert.Equal(admin.Id, dbClaimed.RevokedByAdminId);

        Assert.Equal(RewardTicketStatus.Redeemed, dbRedeemed!.Status);
        Assert.Equal(p1.Id, dbRedeemed.RedeemedByUserId);
        Assert.Equal("aria", dbRedeemed.RedeemedItemKey);
        Assert.Null(dbRedeemed.RevokedAt);

        // Verify AuditLog recorded BULK_REVOKE_TICKETS
        var logs = await factory.AdminAuditLogs.GetRecentAsync();
        Assert.Contains(logs, l => l.Action == AdminAuditActions.BulkRevokeTickets && l.AdminId == admin.Id && l.Reason == "Thu hồi sự kiện test");
    }

    [Fact]
    public async Task AdminRevokeBatch_RevokesOnlyUnredeemedInBatch_Handles404And409AndAuditLog()
    {
        using var factory = new WebPlatformTestFactory();
        var admin = factory.SeedUser("admin_batch", "abatch@ter.com", "AdminPass123!", role: "admin");
        var p1 = factory.SeedUser("p_batch_1", "pbat1@ter.com", "Password123!");
        var p2 = factory.SeedUser("p_batch_2", "pbat2@ter.com", "Password123!");
        factory.SeedSkin("soldier", "Soldier", price: 60000m, status: "active");

        var client = factory.CreateClient();
        var adminToken = await LoginAndGetTokenAsync(client, admin.Username, "AdminPass123!");
        var p1Token = await LoginAndGetTokenAsync(client, p1.Username, "Password123!");
        var p2Token = await LoginAndGetTokenAsync(client, p2.Username, "Password123!");

        // Auth guards + validation guard (empty batchId -> 400) + missing batch -> 404 TICKET_BATCH_NOT_FOUND
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/admin/tickets/revoke-batch", new RevokeBatchTicketsRequest { BatchId = "BATCH-X" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Authorized(HttpMethod.Post, "/api/admin/tickets/revoke-batch", p1Token, new RevokeBatchTicketsRequest { BatchId = "BATCH-X" }))).StatusCode);

        var emptyBatchRes = await client.SendAsync(Authorized(HttpMethod.Post, "/api/admin/tickets/revoke-batch", adminToken, new RevokeBatchTicketsRequest { BatchId = "   " }));
        Assert.Equal(HttpStatusCode.BadRequest, emptyBatchRes.StatusCode);
        Assert.Equal(RewardTicketErrorCodes.InvalidBatchId, (await emptyBatchRes.Content.ReadFromJsonAsync<ApiResponse<object>>(JsonOpts))!.ErrorCode);

        var notFoundRes = await client.SendAsync(Authorized(HttpMethod.Post, "/api/admin/tickets/revoke-batch", adminToken, new RevokeBatchTicketsRequest { BatchId = "BATCH-DOES-NOT-EXIST" }));
        Assert.Equal(HttpStatusCode.NotFound, notFoundRes.StatusCode);
        Assert.Equal(RewardTicketErrorCodes.BatchNotFound, (await notFoundRes.Content.ReadFromJsonAsync<ApiResponse<object>>(JsonOpts))!.ErrorCode);

        // Generate Batch A (4 tickets) and Batch B (2 tickets)
        var batchAGen = (await (await client.SendAsync(Authorized(HttpMethod.Post, "/api/admin/tickets/generate", adminToken, new GenerateTicketsRequest { Quantity = 4, Note = "Batch A" })))
            .Content.ReadFromJsonAsync<ApiResponse<GenerateTicketsResponse>>(JsonOpts))!.Data!;
        var batchBGen = (await (await client.SendAsync(Authorized(HttpMethod.Post, "/api/admin/tickets/generate", adminToken, new GenerateTicketsRequest { Quantity = 2, Note = "Batch B" })))
            .Content.ReadFromJsonAsync<ApiResponse<GenerateTicketsResponse>>(JsonOpts))!.Data!;

        // In Batch A: 1 REDEEMED, 1 CLAIMED, 1 pre-REVOKED, 1 AVAILABLE
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/redeem", p1Token, new RedeemTicketRequest { Code = batchAGen.Codes[0], ItemKey = "soldier" }))).StatusCode);
        var claimedRes = await (await client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/claim", p2Token)))
            .Content.ReadFromJsonAsync<ApiResponse<ClaimTicketResponse>>(JsonOpts);
        Assert.Equal(batchAGen.Codes[1], claimedRes!.Data!.Code);
        var preRevokeTarget = await factory.RewardTickets.GetByCodeAsync(batchAGen.Codes[2]);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Authorized(HttpMethod.Patch, $"/api/admin/tickets/{preRevokeTarget!.Id}/revoke", adminToken))).StatusCode);

        // Revoke Batch A -> must revoke ONLY the 2 revocable tickets (1 CLAIMED + 1 AVAILABLE), leave 1 REDEEMED untouched, leave Batch B untouched!
        var revokeBatchRes = await client.SendAsync(Authorized(HttpMethod.Post, "/api/admin/tickets/revoke-batch", adminToken, new RevokeBatchTicketsRequest
        {
            BatchId = batchAGen.BatchId,
            Reason = "Hết hạn đợt phát quà"
        }));

        Assert.Equal(HttpStatusCode.OK, revokeBatchRes.StatusCode);
        var revokeBatchBody = await revokeBatchRes.Content.ReadFromJsonAsync<ApiResponse<RevokeBatchTicketsResponse>>(JsonOpts);
        Assert.Equal(batchAGen.BatchId, revokeBatchBody!.Data!.BatchId);
        Assert.Equal(4, revokeBatchBody.Data.TotalInBatch);
        Assert.Equal(2, revokeBatchBody.Data.RevokedCount);
        Assert.Equal(1, revokeBatchBody.Data.SkippedRedeemedCount);
        Assert.Equal(1, revokeBatchBody.Data.SkippedAlreadyRevokedCount);

        // Verify REDEEMED ticket in Batch A is intact & Batch B tickets are still AVAILABLE
        Assert.Equal(RewardTicketStatus.Redeemed, (await factory.RewardTickets.GetByCodeAsync(batchAGen.Codes[0]))!.Status);
        Assert.Equal(RewardTicketStatus.Revoked, (await factory.RewardTickets.GetByCodeAsync(batchAGen.Codes[1]))!.Status);
        Assert.Equal(RewardTicketStatus.Revoked, (await factory.RewardTickets.GetByCodeAsync(batchAGen.Codes[3]))!.Status);
        Assert.Equal(RewardTicketStatus.Available, (await factory.RewardTickets.GetByCodeAsync(batchBGen.Codes[0]))!.Status);
        Assert.Equal(RewardTicketStatus.Available, (await factory.RewardTickets.GetByCodeAsync(batchBGen.Codes[1]))!.Status);

        // Calling revoke-batch again on Batch A -> 409 Conflict TICKET_BATCH_NO_REVOCABLE with batch stats
        var secondRevokeRes = await client.SendAsync(Authorized(HttpMethod.Post, "/api/admin/tickets/revoke-batch", adminToken, new RevokeBatchTicketsRequest { BatchId = batchAGen.BatchId }));
        Assert.Equal(HttpStatusCode.Conflict, secondRevokeRes.StatusCode);
        var secondRevokeBody = await secondRevokeRes.Content.ReadFromJsonAsync<ApiResponse<RevokeBatchTicketsResponse>>(JsonOpts);
        Assert.Equal(RewardTicketErrorCodes.BatchNoRevocable, secondRevokeBody!.ErrorCode);
        Assert.Equal(4, secondRevokeBody.Data!.TotalInBatch);
        Assert.Equal(0, secondRevokeBody.Data.RevokedCount);
        Assert.Equal(1, secondRevokeBody.Data.SkippedRedeemedCount);
        Assert.Equal(3, secondRevokeBody.Data.SkippedAlreadyRevokedCount);

        // Verify AuditLog recorded REVOKE_TICKET_BATCH & actions endpoint exposes both new actions
        var logs = await factory.AdminAuditLogs.GetRecentAsync();
        Assert.Contains(logs, l => l.Action == AdminAuditActions.RevokeTicketBatch && l.TargetUserId == batchAGen.BatchId);

        var actionsRes = await client.SendAsync(Authorized(HttpMethod.Get, "/api/admin/audit-logs/actions", adminToken));
        var actions = (await actionsRes.Content.ReadFromJsonAsync<ApiResponse<List<string>>>(JsonOpts))!.Data!;
        Assert.Contains(AdminAuditActions.BulkRevokeTickets, actions);
        Assert.Contains(AdminAuditActions.RevokeTicketBatch, actions);
    }
}

