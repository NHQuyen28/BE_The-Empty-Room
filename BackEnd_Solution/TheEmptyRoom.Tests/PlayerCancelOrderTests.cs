using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;
using PayOS.Models.V2.PaymentRequests;
using TheEmptyRoom.CoreAPI.DTOs.Requests;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;
using Xunit;

namespace TheEmptyRoom.Tests;

/// <summary>
/// Tests for player self-cancellation endpoint: POST /api/payments/{orderCode:long}/cancel
/// Covers ownership isolation (404), atomic pending -> cancel transition (200), terminal conflict (409),
/// PayOS best-effort link cancellation, immediate re-checkout without 409 PAYMENT_PENDING_EXISTS,
/// and Admin Store order filter + stats separation (cancelledOrders vs failedOrders).
/// </summary>
public class PlayerCancelOrderTests
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    private static HttpRequestMessage Authorized(HttpMethod method, string url, string token, object? body = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body != null) req.Content = JsonContent.Create(body);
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

    private static Payment SeedPayment(
        WebPlatformTestFactory factory,
        User owner,
        long orderCode,
        string itemKey,
        string status,
        decimal amount = 50000m,
        DateTime? expiryTime = null,
        string? note = null)
    {
        var now = DateTime.UtcNow;
        var payment = new Payment
        {
            OrderCode = orderCode,
            UserId = owner.Id!,
            Username = owner.Username,
            UserEmail = owner.Email,
            ItemKey = itemKey,
            ItemName = "Shadow Skin",
            Amount = amount,
            PaymentGateway = "PayOS",
            Description = $"TER{orderCode}",
            CheckoutUrl = $"https://pay.payos.vn/web/{orderCode}",
            Status = status,
            CreatedAt = now,
            ExpiryTime = expiryTime ?? now.AddMinutes(5),
            Note = note
        };
        factory.Payments.CreateAsync(payment).GetAwaiter().GetResult();
        return payment;
    }

    [Fact]
    public async Task Case1_OwnerCancelsPendingOrder_Returns200_CancelsPayOS_AndAllowsImmediateReCheckout()
    {
        using var baseFactory = new WebPlatformTestFactory();
        var userA = baseFactory.SeedUser("player_a", "playera@ter.com", "Pass123!");
        await baseFactory.Skins.CreateAsync(new Skin
        {
            ItemKey = "shadow",
            Name = "Shadow Skin",
            Price = 50000m,
            Status = "active",
            ImageUrl = "https://cdn.ter.com/shadow.png",
            ImageUrls = new List<string> { "https://cdn.ter.com/shadow.png" }
        });

        var existingOrder = SeedPayment(baseFactory, userA, 9001001L, "shadow", PaymentStatus.Pending);

        var payOsMock = new Mock<IPayOSPaymentService>();
        payOsMock.SetupGet(s => s.IsConfigured).Returns(true);
        payOsMock.Setup(s => s.CancelPayOSLinkAsync(existingOrder.OrderCode, It.IsAny<string?>()))
            .ReturnsAsync(true);
        payOsMock.Setup(s => s.CreateAsync(userA.Id!, "shadow", It.IsAny<decimal?>(), It.IsAny<DateTime?>(), It.IsAny<long?>()))
            .Returns(async (string uid, string key, decimal? _, DateTime? _, long? _) =>
            {
                // Verify no active pending order blocks re-checkout
                var activePending = await baseFactory.Payments.GetActivePendingByUserAndItemAsync(uid, key, DateTime.UtcNow);
                Assert.Null(activePending);
                return new CreatePaymentLinkResponse
                {
                    OrderCode = 9001002L,
                    Amount = 50000,
                    CheckoutUrl = "https://pay.payos.vn/web/9001002",
                    ExpiredAt = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds()
                };
            });

        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IPayOSPaymentService>();
                services.AddSingleton(payOsMock.Object);
            });
        });

        using var client = factory.CreateClient();
        var tokenA = await LoginAsync(client, userA.Username, "Pass123!");

        // Cancel pending order with custom reason (should be prefixed with "Người chơi chủ động hủy: ")
        var cancelRes = await client.SendAsync(Authorized(
            HttpMethod.Post,
            $"/api/payments/{existingOrder.OrderCode}/cancel",
            tokenA,
            new CancelMyOrderRequest { Reason = "Đổi ý muốn chọn skin khác" }));

        Assert.Equal(HttpStatusCode.OK, cancelRes.StatusCode);
        var cancelBody = await cancelRes.Content.ReadFromJsonAsync<ApiResponse<PaymentResponse>>(JsonOpts);
        Assert.NotNull(cancelBody);
        Assert.True(cancelBody!.Success);
        Assert.Equal(PaymentStatus.Cancelled, cancelBody.Data!.Status);
        Assert.Contains("Người chơi", cancelBody.Data.Note);
        Assert.Contains("Đổi ý muốn chọn skin khác", cancelBody.Data.Note);
        Assert.Equal(existingOrder.OrderCode, cancelBody.Data.OrderCode);

        // Verify DB persisted status=cancel & PayOS cancel was called with exact note
        var dbOrder = await baseFactory.Payments.GetByOrderCodeAsync(existingOrder.OrderCode);
        Assert.Equal(PaymentStatus.Cancelled, dbOrder!.Status);
        Assert.Equal(cancelBody.Data.Note, dbOrder.Note);
        payOsMock.Verify(s => s.CancelPayOSLinkAsync(existingOrder.OrderCode, cancelBody.Data.Note), Times.Once);

        // Verify User A did NOT receive skin and can immediately re-checkout without 409 PAYMENT_PENDING_EXISTS
        var dbUser = await baseFactory.Users.GetByIdAsync(userA.Id!);
        Assert.DoesNotContain("shadow", dbUser!.OwnedItemKeys);

        var reCheckoutRes = await client.SendAsync(Authorized(
            HttpMethod.Post,
            "/api/payments/checkout",
            tokenA,
            new CreateCheckoutRequest { ItemKey = "shadow" }));
        Assert.Equal(HttpStatusCode.OK, reCheckoutRes.StatusCode);
    }

    [Fact]
    public async Task Case1b_OwnerCancelsWithEmptyBody_UsesDefaultPlayerReason()
    {
        using var factory = new WebPlatformTestFactory();
        var user = factory.SeedUser("player_empty", "empty@ter.com", "Pass123!");
        var order = SeedPayment(factory, user, 9001099L, "shadow", PaymentStatus.Pending);

        using var client = factory.CreateClient();
        var token = await LoginAsync(client, user.Username, "Pass123!");

        var res = await client.SendAsync(Authorized(
            HttpMethod.Post,
            $"/api/payments/{order.OrderCode}/cancel",
            token));

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<ApiResponse<PaymentResponse>>(JsonOpts);
        Assert.Equal(PaymentStatus.Cancelled, body!.Data!.Status);
        Assert.Equal("Người chơi chủ động hủy giao dịch trên màn hình QR.", body.Data.Note);
    }

    [Fact]
    public async Task Case2_OtherUserCannotCancelOrder_Returns404NotFound()
    {
        using var factory = new WebPlatformTestFactory();
        var userA = factory.SeedUser("owner_a", "ownera@ter.com", "Pass123!");
        var userB = factory.SeedUser("other_b", "otherb@ter.com", "Pass123!");
        var orderA = SeedPayment(factory, userA, 9002001L, "shadow", PaymentStatus.Pending);

        using var client = factory.CreateClient();
        var tokenB = await LoginAsync(client, userB.Username, "Pass123!");

        var res = await client.SendAsync(Authorized(
            HttpMethod.Post,
            $"/api/payments/{orderA.OrderCode}/cancel",
            tokenB,
            new CancelMyOrderRequest { Reason = "Trying IDOR" }));

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);

        // Order A remains untouched (pending)
        var dbOrder = await factory.Payments.GetByOrderCodeAsync(orderA.OrderCode);
        Assert.Equal(PaymentStatus.Pending, dbOrder!.Status);
    }

    [Theory]
    [InlineData(PaymentStatus.Paid)]
    [InlineData(PaymentStatus.Failed)]
    [InlineData(PaymentStatus.Cancelled)]
    public async Task Case3_TerminalOrderCannotBeCancelled_Returns409OrderAlreadyTerminal(string terminalStatus)
    {
        using var factory = new WebPlatformTestFactory();
        var user = factory.SeedUser($"term_{terminalStatus}", $"term_{terminalStatus}@ter.com", "Pass123!");
        var order = SeedPayment(factory, user, 9003001L, "shadow", terminalStatus);

        using var client = factory.CreateClient();
        var token = await LoginAsync(client, user.Username, "Pass123!");

        var res = await client.SendAsync(Authorized(
            HttpMethod.Post,
            $"/api/payments/{order.OrderCode}/cancel",
            token,
            new CancelMyOrderRequest()));

        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<ApiResponse<object>>(JsonOpts);
        Assert.NotNull(body);
        Assert.False(body!.Success);
        Assert.Equal(AuthErrorCodes.OrderAlreadyTerminal, body.ErrorCode);
    }

    [Fact]
    public async Task Case4_AnonymousRequest_Returns401Unauthorized()
    {
        using var factory = new WebPlatformTestFactory();
        using var client = factory.CreateClient();

        var res = await client.PostAsJsonAsync("/api/payments/9004001/cancel", new CancelMyOrderRequest());
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Case5_AdminOrdersFilterAndStats_SeparateCancelledFromFailedAndExcludeFromRevenue()
    {
        using var factory = new WebPlatformTestFactory();
        var admin = factory.SeedUser("admin_pay", "adminpay@ter.com", "AdminPass123!", role: "admin");
        var user = factory.SeedUser("buyer_pay", "buyerpay@ter.com", "Pass123!");

        var pendingOrder = SeedPayment(factory, user, 9005001L, "shadow", PaymentStatus.Pending, amount: 50000m);
        SeedPayment(factory, user, 9005002L, "viper", PaymentStatus.Failed, amount: 60000m, note: "Đơn hết hạn 5 phút");
        SeedPayment(factory, user, 9005003L, "ghost", PaymentStatus.Paid, amount: 70000m);

        using var client = factory.CreateClient();
        var userToken = await LoginAsync(client, user.Username, "Pass123!");
        var adminToken = await LoginAsync(client, admin.Username, "AdminPass123!");

        // Player cancels pendingOrder
        var cancelRes = await client.SendAsync(Authorized(
            HttpMethod.Post,
            $"/api/payments/{pendingOrder.OrderCode}/cancel",
            userToken,
            new CancelMyOrderRequest { Reason = "Người chơi chủ động hủy giao dịch trên màn hình QR." }));
        Assert.Equal(HttpStatusCode.OK, cancelRes.StatusCode);

        // Admin filters GET /api/admin/store/orders?status=cancel
        var adminOrdersRes = await client.SendAsync(Authorized(
            HttpMethod.Get,
            "/api/admin/store/orders?status=cancel",
            adminToken));
        Assert.Equal(HttpStatusCode.OK, adminOrdersRes.StatusCode);
        var ordersBody = await adminOrdersRes.Content.ReadFromJsonAsync<ApiResponse<PagedResponse<PaymentResponse>>>(JsonOpts);
        Assert.Single(ordersBody!.Data!.Items);
        var cancelledItem = ordersBody.Data.Items[0];
        Assert.Equal(pendingOrder.OrderCode, cancelledItem.OrderCode);
        Assert.Equal(PaymentStatus.Cancelled, cancelledItem.Status);
        Assert.Contains("Người chơi", cancelledItem.Note);

        // Admin checks GET /api/admin/store/stats -> cancelledOrders=1, failedOrders=1, totalRevenue=70000 only
        var statsRes = await client.SendAsync(Authorized(
            HttpMethod.Get,
            "/api/admin/store/stats",
            adminToken));
        Assert.Equal(HttpStatusCode.OK, statsRes.StatusCode);
        var statsBody = await statsRes.Content.ReadFromJsonAsync<ApiResponse<AdminStoreStatsResponse>>(JsonOpts);
        Assert.Equal(70000m, statsBody!.Data!.TotalRevenue);
        Assert.Equal(3, statsBody.Data.TotalOrders);
        Assert.Equal(1, statsBody.Data.SuccessOrders);
        Assert.Equal(1, statsBody.Data.CancelledOrders);
        Assert.Equal(1, statsBody.Data.FailedOrders);
        Assert.Equal(0, statsBody.Data.PendingOrders);
    }
}
