using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using Moq;
using PayOS;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;
using TheEmptyRoom.Infrastructure.Repositories;
using TheEmptyRoom.Infrastructure.Services;
using Xunit;

namespace TheEmptyRoom.Tests;

public class PaymentTransactionAndExpiryTests
{
    [Fact]
    public void Payment_BsonDeserialization_SupportsFailedStatusAndExpiryTime()
    {
        var json = """
        {
            "_id": { "$oid": "6a8c00d4b36825b4b1df32a9" },
            "userId": { "$oid": "6a85ed0bfe74d50891c427be" },
            "username": "survivor_alex",
            "userEmail": "alex@ter.com",
            "itemKey": "soldier",
            "itemName": "Soldier",
            "orderCode": { "$numberLong": "1787569999" },
            "amount": { "$numberDecimal": "99000" },
            "paymentGateway": "PayOS",
            "Status": "Failed",
            "createdAt": { "$date": "2026-12-08T04:00:00.000Z" },
            "expiryTime": { "$date": "2026-12-08T04:05:00.000Z" },
            "note": "Giao dịch thất bại do quá hạn thanh toán 5 phút"
        }
        """;

        var payment = BsonSerializer.Deserialize<Payment>(BsonDocument.Parse(json));

        Assert.Equal(PaymentStatus.Failed, payment.Status);
        Assert.True(PaymentStatus.IsFailed(payment.Status));
        Assert.True(PaymentStatus.IsTerminal(payment.Status));
        Assert.False(PaymentStatus.IsCancelled(payment.Status));
        Assert.Equal(new DateTime(2026, 12, 8, 4, 5, 0, DateTimeKind.Utc), payment.ExpiryTime);
        Assert.Equal(TimeSpan.FromMinutes(5), payment.ExpiryTime - payment.CreatedAt);
    }

    [Fact]
    public async Task BackgroundWorker_TransitionsExpiredPendingPaymentsToFailed_AndPreservesUnexpiredAndTerminalOrders()
    {
        var paymentRepo = new InMemoryPaymentRepository();
        var now = DateTime.UtcNow;

        // Expired 1 minute ago (created 6 minutes ago)
        await paymentRepo.CreateAsync(new Payment
        {
            OrderCode = 1001,
            UserId = ObjectId.GenerateNewId().ToString(),
            ItemKey = "soldier",
            Amount = 50000,
            Status = PaymentStatus.Pending,
            CreatedAt = now.AddMinutes(-6),
            ExpiryTime = now.AddMinutes(-1)
        });

        // Still active (expires in 4 minutes)
        await paymentRepo.CreateAsync(new Payment
        {
            OrderCode = 1002,
            UserId = ObjectId.GenerateNewId().ToString(),
            ItemKey = "soldier",
            Amount = 50000,
            Status = PaymentStatus.Pending,
            CreatedAt = now.AddMinutes(-1),
            ExpiryTime = now.AddMinutes(4)
        });

        // Already paid 10 minutes ago (terminal — must stay success)
        await paymentRepo.CreateAsync(new Payment
        {
            OrderCode = 1003,
            UserId = ObjectId.GenerateNewId().ToString(),
            ItemKey = "soldier",
            Amount = 50000,
            Status = PaymentStatus.Paid,
            CreatedAt = now.AddMinutes(-10),
            ExpiryTime = now.AddMinutes(-5),
            PaidAt = now.AddMinutes(-9)
        });

        // Admin cancelled 10 minutes ago (terminal — must stay cancel, NOT failed)
        await paymentRepo.CreateAsync(new Payment
        {
            OrderCode = 1004,
            UserId = ObjectId.GenerateNewId().ToString(),
            ItemKey = "soldier",
            Amount = 50000,
            Status = PaymentStatus.Cancelled,
            CreatedAt = now.AddMinutes(-10),
            ExpiryTime = now.AddMinutes(-5),
            Note = "Admin hủy đơn hàng thủ công"
        });

        var services = new ServiceCollection();
        services.AddSingleton<IPaymentRepository>(paymentRepo);
        using var provider = services.BuildServiceProvider();

        var worker = new PaymentExpiryBackgroundService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<PaymentExpiryBackgroundService>.Instance);

        var expiredCount = await worker.SweepOnceAsync();

        Assert.Equal(1, expiredCount);
        Assert.Equal(PaymentStatus.Failed, (await paymentRepo.GetByOrderCodeAsync(1001))!.Status);
        Assert.Equal(PaymentRepository.ExpiredNote, (await paymentRepo.GetByOrderCodeAsync(1001))!.Note);
        Assert.Equal(PaymentStatus.Pending, (await paymentRepo.GetByOrderCodeAsync(1002))!.Status);
        Assert.Equal(PaymentStatus.Paid, (await paymentRepo.GetByOrderCodeAsync(1003))!.Status);
        Assert.Equal(PaymentStatus.Cancelled, (await paymentRepo.GetByOrderCodeAsync(1004))!.Status);
    }

    [Fact]
    public async Task GetStatusAsync_LazilyTransitionsExpiredPendingPaymentToFailed()
    {
        var paymentRepo = new InMemoryPaymentRepository();
        var userRepo = new InMemoryUserRepository();
        var skinRepo = new InMemorySkinRepository();
        var txRunner = new InMemoryMongoTransactionRunner(paymentRepo, userRepo, skinRepo);

        var userId = ObjectId.GenerateNewId().ToString();
        var now = DateTime.UtcNow;
        await paymentRepo.CreateAsync(new Payment
        {
            OrderCode = 2001,
            UserId = userId,
            ItemKey = "vanguard",
            Amount = 99000,
            Status = PaymentStatus.Pending,
            CreatedAt = now.AddMinutes(-6),
            ExpiryTime = now.AddMinutes(-1)
        });

        // Unconfigured PayOS skips remote polling and tests local expiry enforcement
        var client = new PayOSClient(new PayOSOptions { ClientId = "", ApiKey = "", ChecksumKey = "" });
        var service = new PayOSPaymentService(
            client,
            Options.Create(new PayOSSettings()),
            paymentRepo,
            skinRepo,
            userRepo,
            NullLogger<PayOSPaymentService>.Instance,
            txRunner);

        var result = await service.GetStatusAsync(userId, 2001);

        Assert.NotNull(result);
        Assert.Equal(PaymentStatus.Failed, result!.Status);
        Assert.Equal(PaymentStatus.Failed, (await paymentRepo.GetByOrderCodeAsync(2001))!.Status);
        Assert.NotNull(result.ExpiryTime);
    }

    [Fact]
    public async Task AdminCancel_RejectsAlreadyExpiredPendingOrder_AndTransitionsItToFailed()
    {
        var paymentRepo = new InMemoryPaymentRepository();
        var now = DateTime.UtcNow;

        var expiredPending = await paymentRepo.CreateAsync(new Payment
        {
            OrderCode = 3001,
            UserId = ObjectId.GenerateNewId().ToString(),
            ItemKey = "soldier",
            Amount = 50000,
            Status = PaymentStatus.Pending,
            CreatedAt = now.AddMinutes(-7),
            ExpiryTime = now.AddMinutes(-2)
        });

        var activePending = await paymentRepo.CreateAsync(new Payment
        {
            OrderCode = 3002,
            UserId = ObjectId.GenerateNewId().ToString(),
            ItemKey = "soldier",
            Amount = 50000,
            Status = PaymentStatus.Pending,
            CreatedAt = now.AddMinutes(-1),
            ExpiryTime = now.AddMinutes(4)
        });

        // Admin trying to cancel an already-expired order must fail and record it as Failed (not Cancel)
        var expiredCancelResult = await paymentRepo.CancelOrderAsync(expiredPending.Id!, "Admin hủy");
        Assert.False(expiredCancelResult);
        Assert.Equal(PaymentStatus.Failed, (await paymentRepo.GetByOrderCodeAsync(3001))!.Status);

        // Admin cancelling an active pending order succeeds and records it as Cancel
        var activeCancelResult = await paymentRepo.CancelOrderAsync(activePending.Id!, "Admin hủy thủ công");
        Assert.True(activeCancelResult);
        Assert.Equal(PaymentStatus.Cancelled, (await paymentRepo.GetByOrderCodeAsync(3002))!.Status);
    }

    [Fact]
    public async Task CompletePaymentAtomically_CommitsAllThreeCollectionsInOneTransaction()
    {
        var paymentRepo = new InMemoryPaymentRepository();
        var userRepo = new InMemoryUserRepository();
        var skinRepo = new InMemorySkinRepository();
        var txRunner = new InMemoryMongoTransactionRunner(paymentRepo, userRepo, skinRepo);

        var user = new User { Id = ObjectId.GenerateNewId().ToString(), Username = "buyer1", OwnedItemKeys = new List<string>() };
        userRepo.Seed(user);
        var skin = new Skin { Id = ObjectId.GenerateNewId().ToString(), ItemKey = "soldier", Name = "Soldier", Price = 75000, Status = "active" };
        skinRepo.Seed(skin);
        var payment = await paymentRepo.CreateAsync(new Payment
        {
            OrderCode = 4001,
            UserId = user.Id!,
            ItemKey = "soldier",
            Amount = 75000,
            Status = PaymentStatus.Pending
        });

        var client = new PayOSClient(new PayOSOptions { ClientId = "c", ApiKey = "a", ChecksumKey = "k" });
        var service = new PayOSPaymentService(
            client,
            Options.Create(new PayOSSettings { ClientId = "c", ApiKey = "a", ChecksumKey = "k" }),
            paymentRepo,
            skinRepo,
            userRepo,
            NullLogger<PayOSPaymentService>.Instance,
            txRunner);

        var completed = await service.CompletePaymentAtomicallyAsync(payment, "TXN-4001", "Webhook");

        Assert.True(completed);
        Assert.Equal(1, txRunner.ExecutionCount);
        Assert.Equal(0, txRunner.RollbackCount);

        var updatedPayment = await paymentRepo.GetByOrderCodeAsync(4001);
        var updatedUser = await userRepo.GetByIdAsync(user.Id!);
        var updatedSkin = await skinRepo.GetByKeyAsync("soldier");

        Assert.Equal(PaymentStatus.Paid, updatedPayment!.Status);
        Assert.Equal("TXN-4001", updatedPayment.TransactionRef);
        Assert.NotNull(updatedPayment.PaidAt);
        Assert.Contains("soldier", updatedUser!.OwnedItemKeys);
        Assert.Equal(75000, updatedUser.TotalSpent);
        Assert.Equal(1, updatedUser.OrderCount);
        Assert.Equal(1, updatedSkin!.SalesCount);
        Assert.Equal(75000, updatedSkin.Revenue);
    }

    [Fact]
    public async Task CompletePaymentAtomically_RollsBackEntireTransaction_WhenUserMissingOrSkinStepFails()
    {
        var paymentRepo = new InMemoryPaymentRepository();
        var userRepo = new InMemoryUserRepository();
        var skinRepo = new InMemorySkinRepository();
        var txRunner = new InMemoryMongoTransactionRunner(paymentRepo, userRepo, skinRepo);

        var missingUserId = ObjectId.GenerateNewId().ToString();
        var skin = new Skin { Id = ObjectId.GenerateNewId().ToString(), ItemKey = "soldier", Name = "Soldier", Price = 75000, Status = "active" };
        skinRepo.Seed(skin);
        var payment = await paymentRepo.CreateAsync(new Payment
        {
            OrderCode = 5001,
            UserId = missingUserId,
            ItemKey = "soldier",
            Amount = 75000,
            Status = PaymentStatus.Pending
        });

        var client = new PayOSClient(new PayOSOptions { ClientId = "c", ApiKey = "a", ChecksumKey = "k" });
        var service = new PayOSPaymentService(
            client,
            Options.Create(new PayOSSettings { ClientId = "c", ApiKey = "a", ChecksumKey = "k" }),
            paymentRepo,
            skinRepo,
            userRepo,
            NullLogger<PayOSPaymentService>.Instance,
            txRunner);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CompletePaymentAtomicallyAsync(payment, "TXN-5001", "Webhook"));

        // Full rollback: payment MUST remain Pending, skin sales MUST remain 0
        Assert.Equal(1, txRunner.RollbackCount);
        var rolledBackPayment = await paymentRepo.GetByOrderCodeAsync(5001);
        var unchangedSkin = await skinRepo.GetByKeyAsync("soldier");
        Assert.Equal(PaymentStatus.Pending, rolledBackPayment!.Status);
        Assert.Null(rolledBackPayment.PaidAt);
        Assert.Null(rolledBackPayment.TransactionRef);
        Assert.Equal(0, unchangedSkin!.SalesCount);
        Assert.Equal(0, unchangedSkin.Revenue);
    }

    [Fact]
    public async Task CompletePaymentAtomically_EnforcesIsolationIdempotencyAndTerminalStateImmutability()
    {
        var paymentRepo = new InMemoryPaymentRepository();
        var userRepo = new InMemoryUserRepository();
        var skinRepo = new InMemorySkinRepository();
        var txRunner = new InMemoryMongoTransactionRunner(paymentRepo, userRepo, skinRepo);

        var user = new User { Id = ObjectId.GenerateNewId().ToString(), Username = "concurrent_buyer", OwnedItemKeys = new List<string>() };
        userRepo.Seed(user);
        var skin = new Skin { Id = ObjectId.GenerateNewId().ToString(), ItemKey = "hazmat", Name = "Hazmat", Price = 100000, Status = "active" };
        skinRepo.Seed(skin);

        var pendingPayment = await paymentRepo.CreateAsync(new Payment
        {
            OrderCode = 6001,
            UserId = user.Id!,
            ItemKey = "hazmat",
            Amount = 100000,
            Status = PaymentStatus.Pending
        });
        var failedPayment = await paymentRepo.CreateAsync(new Payment
        {
            OrderCode = 6002,
            UserId = user.Id!,
            ItemKey = "hazmat",
            Amount = 100000,
            Status = PaymentStatus.Failed
        });
        var cancelledPayment = await paymentRepo.CreateAsync(new Payment
        {
            OrderCode = 6003,
            UserId = user.Id!,
            ItemKey = "hazmat",
            Amount = 100000,
            Status = PaymentStatus.Cancelled
        });

        var client = new PayOSClient(new PayOSOptions { ClientId = "c", ApiKey = "a", ChecksumKey = "k" });
        var service = new PayOSPaymentService(
            client,
            Options.Create(new PayOSSettings { ClientId = "c", ApiKey = "a", ChecksumKey = "k" }),
            paymentRepo,
            skinRepo,
            userRepo,
            NullLogger<PayOSPaymentService>.Instance,
            txRunner);

        // Simulate 10 concurrent webhook + polling completions racing on the same pending order
        var tasks = Enumerable.Range(0, 10)
            .Select(i => service.CompletePaymentAtomicallyAsync(pendingPayment, $"REF-{i}", "Race"))
            .ToArray();
        var results = await Task.WhenAll(tasks);

        // Exactly ONE transaction wins; no double-crediting!
        Assert.Equal(1, results.Count(r => r));
        var updatedUser = await userRepo.GetByIdAsync(user.Id!);
        var updatedSkin = await skinRepo.GetByKeyAsync("hazmat");
        Assert.Equal(100000, updatedUser!.TotalSpent);
        Assert.Equal(1, updatedUser.OrderCount);
        Assert.Equal(1, updatedSkin!.SalesCount);
        Assert.Equal(100000, updatedSkin.Revenue);

        // Failed and Cancelled terminal orders MUST NOT transition to Paid
        Assert.False(await service.CompletePaymentAtomicallyAsync(failedPayment, "LATE-1", "Late"));
        Assert.False(await service.CompletePaymentAtomicallyAsync(cancelledPayment, "LATE-2", "Late"));
        Assert.Equal(PaymentStatus.Failed, (await paymentRepo.GetByOrderCodeAsync(6002))!.Status);
        Assert.Equal(PaymentStatus.Cancelled, (await paymentRepo.GetByOrderCodeAsync(6003))!.Status);
        Assert.Equal(1, updatedUser.OrderCount);
        Assert.Equal(1, updatedSkin.SalesCount);
    }

    [Fact]
    public async Task AdminDashboard_SeparatesFailedAndCancelledOrdersInKpisAndActivities()
    {
        var payRepo = new Mock<IPaymentRepository>();
        var userRepo = new Mock<IUserRepository>();

        payRepo.Setup(r => r.ExpirePendingPaymentsAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);
        payRepo.Setup(r => r.GetAllPaymentsAsync()).ReturnsAsync(new List<Payment>
        {
            new() { Amount = 100000, Status = PaymentStatus.Paid },
            new() { Amount = 50000, Status = PaymentStatus.Pending },
            new() { Amount = 40000, Status = PaymentStatus.Cancelled },
            new() { Amount = 30000, Status = PaymentStatus.Failed },
            new() { Amount = 20000, Status = PaymentStatus.LegacyFailed }
        });
        payRepo.Setup(r => r.GetRecentPaymentsAsync(10)).ReturnsAsync(new List<Payment>
        {
            new() { Id = "p-fail", OrderCode = 9001, Username = "u1", ItemName = "Soldier", Amount = 30000, Status = PaymentStatus.Failed, Note = PaymentRepository.ExpiredNote, CreatedAt = DateTime.UtcNow },
            new() { Id = "p-cancel", OrderCode = 9002, Username = "u2", ItemName = "Vanguard", Amount = 40000, Status = PaymentStatus.Cancelled, CreatedAt = DateTime.UtcNow.AddSeconds(-10) }
        });
        userRepo.Setup(r => r.GetTotalUsersCountAsync()).ReturnsAsync(10);
        userRepo.Setup(r => r.GetPayingUsersCountAsync()).ReturnsAsync(1);
        userRepo.Setup(r => r.GetRecentUsersAsync(10)).ReturnsAsync(new List<User>());

        var dashboard = new AdminDashboardService(payRepo.Object, userRepo.Object);

        var kpis = await dashboard.GetKpisAsync();
        Assert.Equal(5, kpis.OrderStats.Total);
        Assert.Equal(1, kpis.OrderStats.Success);
        Assert.Equal(1, kpis.OrderStats.Pending);
        Assert.Equal(1, kpis.OrderStats.Cancel);
        Assert.Equal(2, kpis.OrderStats.Failed);

        var activities = await dashboard.GetActivitiesAsync(10);
        Assert.Equal(2, activities.Count);
        var failedAct = activities.Single(a => a.Id == "p-fail");
        var cancelAct = activities.Single(a => a.Id == "p-cancel");
        Assert.Equal("Thất bại", failedAct.StatusText);
        Assert.Equal("danger", failedAct.StatusType);
        Assert.Equal("Đã hủy", cancelAct.StatusText);
        Assert.Equal("warning", cancelAct.StatusType);
    }
}
