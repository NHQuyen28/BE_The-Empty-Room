using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using TheEmptyRoom.CoreAPI.DTOs.Requests;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.Infrastructure.Models;
using Xunit;

namespace TheEmptyRoom.Tests;

/// <summary>
/// Comprehensive integration tests for the Friends module and Option (b) Reward Ticket Gifting:
/// - Search privacy (zero PII, excludes self/BANNED/PENDING, accurate relationStatus)
/// - Friend request lifecycle (send, cross-request autoAccepted, accept, reject, cancel, unfriend, IDOR protection)
/// - Ticket gifting Option (b) (max 1 active CLAIMED ticket/user -> 409 FRIEND_ALREADY_HAS_TICKET)
/// - Transfer audit log, Admin visibility, recipient redeem, sender blocked from reusing gifted code, Unity my-key compatibility
/// </summary>
public class FriendsAndTicketGiftingTests
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    private static HttpRequestMessage Authorized(HttpMethod method, string url, string token, object? body = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) req.Content = JsonContent.Create(body);
        return req;
    }

    private static async Task<string> LoginAsync(HttpClient client, string username, string password)
    {
        var res = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            UsernameOrEmail = username,
            Password = password,
            Platform = "web"
        });
        res.EnsureSuccessStatusCode();
        var body = await res.Content.ReadFromJsonAsync<ApiResponse<AuthResponse>>(JsonOpts);
        return body!.Data!.Token;
    }

    [Fact]
    public async Task SearchUsers_NeverLeaksPii_HidesSelfBannedPending_AndReturnsAccurateRelationStatus()
    {
        using var factory = new WebPlatformTestFactory();
        var alice = factory.SeedUser("alice_hero", "alice@secret.com", "Pass123!");
        var bob = factory.SeedUser("alice_bob", "bob@secret.com", "Pass123!");
        var charlie = factory.SeedUser("alice_charlie", "charlie@secret.com", "Pass123!");
        factory.SeedUser("alice_banned", "banned@secret.com", "Pass123!", status: "BANNED");
        factory.SeedUser("alice_pending", "pending@secret.com", "Pass123!", status: "PENDING", verified: false);

        using var client = factory.CreateClient();
        var aliceToken = await LoginAsync(client, alice.Username, "Pass123!");
        var charlieToken = await LoginAsync(client, charlie.Username, "Pass123!");

        // Alice sends request to Bob; Charlie sends request to Alice
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Authorized(HttpMethod.Post, "/api/friends/requests", aliceToken, new SendFriendRequestDto { TargetUserId = bob.Id }))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Authorized(HttpMethod.Post, "/api/friends/requests", charlieToken, new SendFriendRequestDto { TargetUserId = alice.Id }))).StatusCode);

        var searchRes = await client.SendAsync(Authorized(HttpMethod.Get, "/api/friends/search?q=alice&limit=10", aliceToken));
        Assert.Equal(HttpStatusCode.OK, searchRes.StatusCode);

        var rawJson = await searchRes.Content.ReadAsStringAsync();
        // Zero PII leakage
        Assert.DoesNotContain("bob@secret.com", rawJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("charlie@secret.com", rawJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ownedItemKeys", rawJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("totalSpent", rawJson, StringComparison.OrdinalIgnoreCase);

        var body = JsonSerializer.Deserialize<ApiResponse<List<FriendSearchItemResponse>>>(rawJson, JsonOpts);
        var items = body!.Data!;

        // Only bob & charlie returned (self, BANNED, PENDING excluded)
        Assert.Equal(2, items.Count);
        Assert.DoesNotContain(items, i => i.UserId == alice.Id);
        Assert.Contains(items, i => i.UserId == bob.Id && i.RelationStatus == FriendRelationStatus.PendingSent && !string.IsNullOrEmpty(i.FriendshipId));
        Assert.Contains(items, i => i.UserId == charlie.Id && i.RelationStatus == FriendRelationStatus.PendingReceived && !string.IsNullOrEmpty(i.FriendshipId));
    }

    [Fact]
    public async Task FriendRequestLifecycle_AutoAcceptCrossRequest_IdorGuards_RejectCancelAndUnfriend()
    {
        using var factory = new WebPlatformTestFactory();
        var uA = factory.SeedUser("friend_a", "fa@ter.com", "Pass123!");
        var uB = factory.SeedUser("friend_b", "fb@ter.com", "Pass123!");
        var uC = factory.SeedUser("friend_c", "fc@ter.com", "Pass123!");

        using var client = factory.CreateClient();
        var tokenA = await LoginAsync(client, uA.Username, "Pass123!");
        var tokenB = await LoginAsync(client, uB.Username, "Pass123!");
        var tokenC = await LoginAsync(client, uC.Username, "Pass123!");

        // 1. Self-request -> 400 FRIEND_SELF_REQUEST
        var selfRes = await client.SendAsync(Authorized(HttpMethod.Post, "/api/friends/requests", tokenA, new SendFriendRequestDto { TargetUserId = uA.Id }));
        Assert.Equal(HttpStatusCode.BadRequest, selfRes.StatusCode);
        Assert.Equal(AuthErrorCodes.FriendSelfRequest, (await selfRes.Content.ReadFromJsonAsync<ApiResponse<object>>(JsonOpts))!.ErrorCode);

        // 2. A sends request to B -> PENDING
        var sendAB = await client.SendAsync(Authorized(HttpMethod.Post, "/api/friends/requests", tokenA, new SendFriendRequestDto { TargetUsername = uB.Username }));
        Assert.Equal(HttpStatusCode.OK, sendAB.StatusCode);
        var sendABBody = await sendAB.Content.ReadFromJsonAsync<ApiResponse<SendFriendRequestResponse>>(JsonOpts);
        Assert.Equal(FriendshipStatus.Pending, sendABBody!.Data!.Status);
        Assert.False(sendABBody.Data.AutoAccepted);
        var friendshipABId = sendABBody.Data.FriendshipId;

        // 3. Duplicate A -> B -> 409 FRIEND_REQUEST_ALREADY_SENT
        var dupRes = await client.SendAsync(Authorized(HttpMethod.Post, "/api/friends/requests", tokenA, new SendFriendRequestDto { TargetUserId = uB.Id }));
        Assert.Equal(HttpStatusCode.Conflict, dupRes.StatusCode);
        Assert.Equal(AuthErrorCodes.FriendRequestAlreadySent, (await dupRes.Content.ReadFromJsonAsync<ApiResponse<object>>(JsonOpts))!.ErrorCode);

        // 4. IDOR guard: C cannot accept, reject, or cancel A->B request (403 Forbidden)
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Authorized(HttpMethod.Post, $"/api/friends/requests/{friendshipABId}/accept", tokenC))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Authorized(HttpMethod.Post, $"/api/friends/requests/{friendshipABId}/reject", tokenC))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Authorized(HttpMethod.Delete, $"/api/friends/requests/{friendshipABId}", tokenC))).StatusCode);

        // 5. Cross-request: B sends request to A -> autoAccepted = true!
        var crossRes = await client.SendAsync(Authorized(HttpMethod.Post, "/api/friends/requests", tokenB, new SendFriendRequestDto { TargetUserId = uA.Id }));
        Assert.Equal(HttpStatusCode.OK, crossRes.StatusCode);
        var crossBody = await crossRes.Content.ReadFromJsonAsync<ApiResponse<SendFriendRequestResponse>>(JsonOpts);
        Assert.True(crossBody!.Data!.AutoAccepted);
        Assert.Equal(FriendshipStatus.Accepted, crossBody.Data.Status);

        // Verify GET /api/friends returns each other
        var friendsA = await (await client.SendAsync(Authorized(HttpMethod.Get, "/api/friends", tokenA)))
            .Content.ReadFromJsonAsync<ApiResponse<PagedResponse<FriendItemResponse>>>(JsonOpts);
        Assert.Single(friendsA!.Data!.Items);
        Assert.Equal(uB.Id, friendsA.Data.Items[0].UserId);

        // 6. A sends to C -> C rejects -> A can re-send cleanly (record deleted on reject)
        var sendAC = await (await client.SendAsync(Authorized(HttpMethod.Post, "/api/friends/requests", tokenA, new SendFriendRequestDto { TargetUserId = uC.Id })))
            .Content.ReadFromJsonAsync<ApiResponse<SendFriendRequestResponse>>(JsonOpts);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Authorized(HttpMethod.Post, $"/api/friends/requests/{sendAC!.Data!.FriendshipId}/reject", tokenC))).StatusCode);

        // Re-send A -> C then A cancels sent request
        var resendAC = await (await client.SendAsync(Authorized(HttpMethod.Post, "/api/friends/requests", tokenA, new SendFriendRequestDto { TargetUserId = uC.Id })))
            .Content.ReadFromJsonAsync<ApiResponse<SendFriendRequestResponse>>(JsonOpts);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Authorized(HttpMethod.Delete, $"/api/friends/requests/{resendAC!.Data!.FriendshipId}", tokenA))).StatusCode);

        // 7. Unfriend A & B -> deleted cleanly
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Authorized(HttpMethod.Delete, $"/api/friends/{uB.Id}", tokenA))).StatusCode);
        var friendsAfterUnfriend = await (await client.SendAsync(Authorized(HttpMethod.Get, "/api/friends", tokenA)))
            .Content.ReadFromJsonAsync<ApiResponse<PagedResponse<FriendItemResponse>>>(JsonOpts);
        Assert.Empty(friendsAfterUnfriend!.Data!.Items);
    }

    [Fact]
    public async Task TicketGiftingOptionB_Guards_RejectSelfStrangerOptionBRedeemedUnownedRevoked()
    {
        using var factory = new WebPlatformTestFactory();
        var admin = factory.SeedUser("admin_gift_g", "agiftg@ter.com", "AdminPass123!", role: "admin");
        var userA = factory.SeedUser("gifter_ag", "gag@ter.com", "Pass123!");
        var userB = factory.SeedUser("friend_bg", "gbg@ter.com", "Pass123!");
        var stranger = factory.SeedUser("stranger_cg", "gcg@ter.com", "Pass123!");
        factory.SeedSkin("aria", "Aria", price: 79000m, status: "active");

        using var client = factory.CreateClient();
        var adminToken = await LoginAsync(client, admin.Username, "AdminPass123!");
        var tokenA = await LoginAsync(client, userA.Username, "Pass123!");
        var tokenB = await LoginAsync(client, userB.Username, "Pass123!");

        // Make A and B friends
        var reqAB = await (await client.SendAsync(Authorized(HttpMethod.Post, "/api/friends/requests", tokenA, new SendFriendRequestDto { TargetUserId = userB.Id })))
            .Content.ReadFromJsonAsync<ApiResponse<SendFriendRequestResponse>>(JsonOpts);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Authorized(HttpMethod.Post, $"/api/friends/requests/{reqAB!.Data!.FriendshipId}/accept", tokenB))).StatusCode);

        // Generate 3 universal tickets
        var genBody = await (await client.SendAsync(Authorized(HttpMethod.Post, "/api/admin/tickets/generate", adminToken, new GenerateTicketsRequest { Quantity = 3, Note = "Gift Guard Test" })))
            .Content.ReadFromJsonAsync<ApiResponse<GenerateTicketsResponse>>(JsonOpts);

        // Both A and B claim 1 ticket via Unity endpoint POST /api/tickets/claim
        var claimA = await (await client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/claim", tokenA)))
            .Content.ReadFromJsonAsync<ApiResponse<ClaimTicketResponse>>(JsonOpts);
        var claimB = await (await client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/claim", tokenB)))
            .Content.ReadFromJsonAsync<ApiResponse<ClaimTicketResponse>>(JsonOpts);
        var codeA = claimA!.Data!.Code!;
        var codeB = claimB!.Data!.Code!;
        var codeUnclaimed = genBody!.Data!.Codes.Single(c => c != codeA && c != codeB);

        // Guard 1: Self-transfer -> 400 TICKET_SELF_TRANSFER
        var selfGift = await client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/send-to-friend", tokenA, new SendTicketToFriendRequest { Code = codeA, FriendUserId = userA.Id! }));
        Assert.Equal(HttpStatusCode.BadRequest, selfGift.StatusCode);
        Assert.Equal(AuthErrorCodes.TicketSelfTransfer, (await selfGift.Content.ReadFromJsonAsync<ApiResponse<object>>(JsonOpts))!.ErrorCode);

        // Guard 2: Non-friend -> 403 NOT_FRIENDS
        var strangerGift = await client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/send-to-friend", tokenA, new SendTicketToFriendRequest { Code = codeA, FriendUserId = stranger.Id! }));
        Assert.Equal(HttpStatusCode.Forbidden, strangerGift.StatusCode);
        Assert.Equal(AuthErrorCodes.NotFriends, (await strangerGift.Content.ReadFromJsonAsync<ApiResponse<object>>(JsonOpts))!.ErrorCode);

        // Guard 3: OPTION (B) — Friend B already holds 1 CLAIMED ticket -> 409 FRIEND_ALREADY_HAS_TICKET, A's ticket untouched!
        var optionBBlock = await client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/send-to-friend", tokenA, new SendTicketToFriendRequest { Code = codeA, FriendUserId = userB.Id!, Message = "Happy birthday!" }));
        Assert.Equal(HttpStatusCode.Conflict, optionBBlock.StatusCode);
        Assert.Equal(AuthErrorCodes.FriendAlreadyHasTicket, (await optionBBlock.Content.ReadFromJsonAsync<ApiResponse<object>>(JsonOpts))!.ErrorCode);
        Assert.Equal(userA.Id, (await factory.RewardTickets.GetByCodeAsync(codeA))!.ClaimedByUserId);

        // B redeems their own ticket -> now B has 0 CLAIMED tickets
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/redeem", tokenB, new RedeemTicketRequest { Code = codeB, ItemKey = "aria" }))).StatusCode);

        // Guard 4: Trying to gift an already-REDEEMED ticket -> 409 TICKET_ALREADY_USED
        var giftRedeemed = await client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/send-to-friend", tokenA, new SendTicketToFriendRequest { Code = codeB, FriendUserId = userB.Id! }));
        Assert.Equal(HttpStatusCode.Conflict, giftRedeemed.StatusCode);
        Assert.Equal("TICKET_ALREADY_USED", (await giftRedeemed.Content.ReadFromJsonAsync<ApiResponse<object>>(JsonOpts))!.ErrorCode);

        // Guard 5: Trying to gift an unclaimed (AVAILABLE) ticket not owned by A -> 403 TICKET_NOT_OWNED
        var giftUnowned = await client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/send-to-friend", tokenA, new SendTicketToFriendRequest { Code = codeUnclaimed, FriendUserId = userB.Id! }));
        Assert.Equal(HttpStatusCode.Forbidden, giftUnowned.StatusCode);
        Assert.Equal(AuthErrorCodes.TicketNotOwned, (await giftUnowned.Content.ReadFromJsonAsync<ApiResponse<object>>(JsonOpts))!.ErrorCode);

        // Guard 6: Trying to gift a REVOKED ticket -> 409 TICKET_REVOKED
        var unclaimedDoc = await factory.RewardTickets.GetByCodeAsync(codeUnclaimed);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Authorized(HttpMethod.Patch, $"/api/admin/tickets/{unclaimedDoc!.Id}/revoke", adminToken))).StatusCode);
        var giftRevoked = await client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/send-to-friend", tokenA, new SendTicketToFriendRequest { Code = codeUnclaimed, FriendUserId = userB.Id! }));
        Assert.Equal(HttpStatusCode.Conflict, giftRevoked.StatusCode);
        Assert.Equal("TICKET_REVOKED", (await giftRevoked.Content.ReadFromJsonAsync<ApiResponse<object>>(JsonOpts))!.ErrorCode);
    }

    [Fact]
    public async Task TicketGiftingOptionB_HappyPath_TransfersAtomically_TracksHistory_BlocksSenderReuse_AndKeepsUnityMyKey()
    {
        using var factory = new WebPlatformTestFactory();
        var admin = factory.SeedUser("admin_gift_ok", "agiftok@ter.com", "AdminPass123!", role: "admin");
        var userA = factory.SeedUser("gifter_ok", "gaok@ter.com", "Pass123!");
        var userB = factory.SeedUser("friend_ok", "gbok@ter.com", "Pass123!");
        factory.SeedSkin("soldier", "Soldier", price: 65000m, status: "active");

        using var client = factory.CreateClient();
        var adminToken = await LoginAsync(client, admin.Username, "AdminPass123!");
        var tokenA = await LoginAsync(client, userA.Username, "Pass123!");
        var tokenB = await LoginAsync(client, userB.Username, "Pass123!");

        // Make A and B friends
        var reqAB = await (await client.SendAsync(Authorized(HttpMethod.Post, "/api/friends/requests", tokenA, new SendFriendRequestDto { TargetUserId = userB.Id })))
            .Content.ReadFromJsonAsync<ApiResponse<SendFriendRequestResponse>>(JsonOpts);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Authorized(HttpMethod.Post, $"/api/friends/requests/{reqAB!.Data!.FriendshipId}/accept", tokenB))).StatusCode);

        // Generate 1 universal ticket & A claims it via Unity endpoint POST /api/tickets/claim
        Assert.Equal(HttpStatusCode.Created, (await client.SendAsync(Authorized(HttpMethod.Post, "/api/admin/tickets/generate", adminToken, new GenerateTicketsRequest { Quantity = 1, Note = "Gift OK" }))).StatusCode);
        var claimA = await (await client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/claim", tokenA)))
            .Content.ReadFromJsonAsync<ApiResponse<ClaimTicketResponse>>(JsonOpts);
        Assert.Equal("CLAIMED", claimA!.Data!.Status);
        var codeA = claimA.Data.Code!;

        // A gifts codeA to Friend B (who has 0 active tickets)
        var giftOk = await client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/send-to-friend", tokenA, new SendTicketToFriendRequest
        {
            Code = codeA,
            FriendUserId = userB.Id!,
            Message = "  Tặng bạn skin mới nè!  "
        }));
        Assert.Equal(HttpStatusCode.OK, giftOk.StatusCode);
        var giftBody = await giftOk.Content.ReadFromJsonAsync<ApiResponse<SendTicketToFriendResponse>>(JsonOpts);
        Assert.Equal(codeA, giftBody!.Data!.Code);
        Assert.Equal(userB.Id, giftBody.Data.ToUserId);
        Assert.Equal(userB.Username, giftBody.Data.ToUsername);
        Assert.Equal("Tặng bạn skin mới nè!", giftBody.Data.Message);

        // A now has 0 tickets; B has codeA in BOTH /api/tickets/my-key (Unity compatible!) and /api/tickets/my-tickets
        var myTicketsA = await (await client.SendAsync(Authorized(HttpMethod.Get, "/api/tickets/my-tickets", tokenA)))
            .Content.ReadFromJsonAsync<ApiResponse<List<MyTicketItemResponse>>>(JsonOpts);
        Assert.Empty(myTicketsA!.Data!);

        var myKeyB = await (await client.SendAsync(Authorized(HttpMethod.Get, "/api/tickets/my-key", tokenB)))
            .Content.ReadFromJsonAsync<ApiResponse<MyTicketKeyResponse>>(JsonOpts);
        Assert.True(myKeyB!.Data!.HasKey);
        Assert.Equal("HAS_UNUSED_KEY", myKeyB.Data.Status);
        Assert.Equal(codeA, myKeyB.Data.Code);
        Assert.Equal(userA.Username, myKeyB.Data.GiftedByUsername);

        var myTicketsB = await (await client.SendAsync(Authorized(HttpMethod.Get, "/api/tickets/my-tickets", tokenB)))
            .Content.ReadFromJsonAsync<ApiResponse<List<MyTicketItemResponse>>>(JsonOpts);
        Assert.Single(myTicketsB!.Data!);
        Assert.Equal(1, myTicketsB.Data![0].TransferCount);
        Assert.Equal(userA.Username, myTicketsB.Data[0].GiftedByUsername);

        // Transfers history: A sees "sent", B sees "received"
        var transfersA = await (await client.SendAsync(Authorized(HttpMethod.Get, "/api/tickets/transfers?type=sent", tokenA)))
            .Content.ReadFromJsonAsync<ApiResponse<PagedResponse<TicketTransferItemResponse>>>(JsonOpts);
        Assert.Single(transfersA!.Data!.Items);
        Assert.Equal("sent", transfersA.Data.Items[0].Direction);

        var transfersB = await (await client.SendAsync(Authorized(HttpMethod.Get, "/api/tickets/transfers?type=received", tokenB)))
            .Content.ReadFromJsonAsync<ApiResponse<PagedResponse<TicketTransferItemResponse>>>(JsonOpts);
        Assert.Single(transfersB!.Data!.Items);
        Assert.Equal("received", transfersB.Data.Items[0].Direction);

        // Admin /api/admin/tickets sees LastGiftedByUsername & TransferCount
        var adminList = await (await client.SendAsync(Authorized(HttpMethod.Get, $"/api/admin/tickets?search={codeA}", adminToken)))
            .Content.ReadFromJsonAsync<ApiResponse<AdminTicketsListResponse>>(JsonOpts);
        var adminRow = Assert.Single(adminList!.Data!.Items);
        Assert.Equal(userA.Username, adminRow.LastGiftedByUsername);
        Assert.Equal(1, adminRow.TransferCount);

        // SECURITY: User A CANNOT sneakily redeem the code they already gifted to B! (403 TICKET_NOT_OWNED)
        var senderRedeemAttempt = await client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/redeem", tokenA, new RedeemTicketRequest { Code = codeA, ItemKey = "soldier" }));
        Assert.Equal(HttpStatusCode.Forbidden, senderRedeemAttempt.StatusCode);
        Assert.Equal(AuthErrorCodes.TicketNotOwned, (await senderRedeemAttempt.Content.ReadFromJsonAsync<ApiResponse<object>>(JsonOpts))!.ErrorCode);

        // Even if A unfriends B afterward, B STILL keeps the gifted ticket and can redeem it!
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Authorized(HttpMethod.Delete, $"/api/friends/{userB.Id}", tokenA))).StatusCode);

        var bRedeemRes = await client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/redeem", tokenB, new RedeemTicketRequest { Code = codeA, ItemKey = "soldier" }));
        Assert.Equal(HttpStatusCode.OK, bRedeemRes.StatusCode);
        Assert.Contains("soldier", (await factory.Users.GetByIdAsync(userB.Id!))!.OwnedItemKeys);

        // After B redeems, A still cannot reuse it (409 TICKET_ALREADY_USED)
        var senderReplay = await client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets/redeem", tokenA, new RedeemTicketRequest { Code = codeA, ItemKey = "soldier" }));
        Assert.Equal(HttpStatusCode.Conflict, senderReplay.StatusCode);
    }
}
