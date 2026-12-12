using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Repositories;

public class PaymentRepository : IPaymentRepository
{
    private readonly MongoDbContext _context;

    public PaymentRepository(MongoDbContext context) => _context = context;

    public const string ExpiredNote = "Giao dịch thất bại do quá hạn thanh toán 5 phút";

    public async Task<Payment> CreateAsync(Payment payment, IClientSessionHandle? session = null)
    {
        if (payment.CreatedAt == default)
            payment.CreatedAt = DateTime.UtcNow;

        payment.ExpiryTime ??= payment.CreatedAt.Add(Payment.PendingDuration);

        if (session is not null)
        {
            await _context.Payments.InsertOneAsync(session, payment);
        }
        else
        {
            await _context.Payments.InsertOneAsync(payment);
        }
        return payment;
    }

    public async Task<Payment?> GetByIdAsync(string id)
    {
        if (!ObjectId.TryParse(id, out _))
            return null;
        return await _context.Payments.Find(p => p.Id == id).FirstOrDefaultAsync();
    }

    public async Task<Payment?> GetByOrderCodeAsync(long orderCode, IClientSessionHandle? session = null)
    {
        var query = session is not null
            ? _context.Payments.Find(session, payment => payment.OrderCode == orderCode)
            : _context.Payments.Find(payment => payment.OrderCode == orderCode);
        return await query.FirstOrDefaultAsync();
    }

    public async Task<Payment?> GetByOrderCodeForUserAsync(long orderCode, string userId)
    {
        return await _context.Payments
            .Find(payment => payment.OrderCode == orderCode && payment.UserId == userId)
            .FirstOrDefaultAsync();
    }

    public async Task<List<Payment>> GetByUserIdAsync(string userId)
    {
        return await _context.Payments
            .Find(p => p.UserId == userId)
            .SortByDescending(p => p.CreatedAt)
            .ToListAsync();
    }

    private static FilterDefinition<Payment> PendingStatusFilter() =>
        Builders<Payment>.Filter.In(p => p.Status, PaymentStatus.PendingValues);

    private static FilterDefinition<Payment> PastDueFilter(DateTime utcNow)
    {
        var fallbackCutoff = utcNow.Subtract(Payment.PendingDuration);
        return Builders<Payment>.Filter.Or(
            Builders<Payment>.Filter.And(
                Builders<Payment>.Filter.Ne(p => p.ExpiryTime, null),
                Builders<Payment>.Filter.Lte(p => p.ExpiryTime, utcNow)),
            Builders<Payment>.Filter.And(
                Builders<Payment>.Filter.Eq(p => p.ExpiryTime, null),
                Builders<Payment>.Filter.Lte(p => p.CreatedAt, fallbackCutoff)));
    }

    private static FilterDefinition<Payment> NotPastDueFilter(DateTime utcNow)
    {
        var fallbackCutoff = utcNow.Subtract(Payment.PendingDuration);
        return Builders<Payment>.Filter.Or(
            Builders<Payment>.Filter.Gt(p => p.ExpiryTime, utcNow),
            Builders<Payment>.Filter.And(
                Builders<Payment>.Filter.Eq(p => p.ExpiryTime, null),
                Builders<Payment>.Filter.Gt(p => p.CreatedAt, fallbackCutoff)));
    }

    public async Task<bool> MarkPaidAsync(
        long orderCode,
        string? reference,
        string? note = null,
        IClientSessionHandle? session = null)
    {
        var filter = Builders<Payment>.Filter.And(
            Builders<Payment>.Filter.Eq(payment => payment.OrderCode, orderCode),
            PendingStatusFilter());

        var update = Builders<Payment>.Update
            .Set(payment => payment.Status, PaymentStatus.Paid)
            .Set(payment => payment.TransactionRef, reference)
            .Set(payment => payment.PaidAt, DateTime.UtcNow);

        if (!string.IsNullOrWhiteSpace(note))
        {
            update = update.Set(payment => payment.Note, note);
        }

        var result = session is not null
            ? await _context.Payments.UpdateOneAsync(session, filter, update)
            : await _context.Payments.UpdateOneAsync(filter, update);

        return result.ModifiedCount > 0;
    }

    public async Task<bool> MarkFailedAsync(
        long orderCode,
        string? note = null,
        IClientSessionHandle? session = null)
    {
        var filter = Builders<Payment>.Filter.And(
            Builders<Payment>.Filter.Eq(payment => payment.OrderCode, orderCode),
            PendingStatusFilter());

        var update = Builders<Payment>.Update
            .Set(payment => payment.Status, PaymentStatus.Failed)
            .Set(payment => payment.Note, string.IsNullOrWhiteSpace(note) ? "Giao dịch thanh toán thất bại" : note);

        var result = session is not null
            ? await _context.Payments.UpdateOneAsync(session, filter, update)
            : await _context.Payments.UpdateOneAsync(filter, update);

        return result.ModifiedCount > 0;
    }

    public async Task<bool> ExpireIfPastDueAsync(
        long orderCode,
        DateTime utcNow,
        IClientSessionHandle? session = null)
    {
        var filter = Builders<Payment>.Filter.And(
            Builders<Payment>.Filter.Eq(payment => payment.OrderCode, orderCode),
            PendingStatusFilter(),
            PastDueFilter(utcNow));

        var update = Builders<Payment>.Update
            .Set(payment => payment.Status, PaymentStatus.Failed)
            .Set(payment => payment.Note, ExpiredNote);

        var result = session is not null
            ? await _context.Payments.UpdateOneAsync(session, filter, update)
            : await _context.Payments.UpdateOneAsync(filter, update);

        return result.ModifiedCount > 0;
    }

    public async Task<long> ExpirePendingPaymentsAsync(DateTime utcNow, CancellationToken cancellationToken = default)
    {
        var filter = Builders<Payment>.Filter.And(
            PendingStatusFilter(),
            PastDueFilter(utcNow));

        var update = Builders<Payment>.Update
            .Set(payment => payment.Status, PaymentStatus.Failed)
            .Set(payment => payment.Note, ExpiredNote);

        var result = await _context.Payments.UpdateManyAsync(filter, update, cancellationToken: cancellationToken);
        return result.ModifiedCount;
    }

    public async Task<bool> UpdateCheckoutDetailsAsync(long orderCode, string checkoutUrl, string? paymentLinkId, string? qrCode = null)
    {
        var filter = Builders<Payment>.Filter.And(
            Builders<Payment>.Filter.Eq(payment => payment.OrderCode, orderCode),
            PendingStatusFilter());

        var update = Builders<Payment>.Update
            .Set(payment => payment.CheckoutUrl, checkoutUrl)
            .Set(payment => payment.PaymentLinkId, paymentLinkId);

        if (!string.IsNullOrWhiteSpace(qrCode))
        {
            update = update.Set(payment => payment.QrCode, qrCode);
        }

        var result = await _context.Payments.UpdateOneAsync(filter, update);
        return result.ModifiedCount > 0;
    }

    public async Task<bool> UpdateStatusAsync(long orderCode, string status)
    {
        // Enforce state-machine invariant: only pending orders can transition to a terminal state.
        var filter = Builders<Payment>.Filter.And(
            Builders<Payment>.Filter.Eq(payment => payment.OrderCode, orderCode),
            PendingStatusFilter());

        var update = Builders<Payment>.Update.Set(payment => payment.Status, status);
        var result = await _context.Payments.UpdateOneAsync(filter, update);
        return result.ModifiedCount > 0;
    }

    public async Task<bool> CancelOrderAsync(string idOrOrderCode, string? note = null)
    {
        FilterDefinition<Payment> idFilter;
        if (long.TryParse(idOrOrderCode, out var orderCode))
        {
            idFilter = Builders<Payment>.Filter.Eq(p => p.OrderCode, orderCode);
        }
        else if (ObjectId.TryParse(idOrOrderCode, out _))
        {
            idFilter = Builders<Payment>.Filter.Eq(p => p.Id, idOrOrderCode);
        }
        else
        {
            return false;
        }

        var utcNow = DateTime.UtcNow;

        // If this pending order has already exceeded its 5-minute window, transition it to Failed instead of Cancelled.
        var expiredFilter = Builders<Payment>.Filter.And(idFilter, PendingStatusFilter(), PastDueFilter(utcNow));
        var expireUpdate = Builders<Payment>.Update
            .Set(p => p.Status, PaymentStatus.Failed)
            .Set(p => p.Note, ExpiredNote);
        var expiredResult = await _context.Payments.UpdateOneAsync(expiredFilter, expireUpdate);
        if (expiredResult.ModifiedCount > 0)
        {
            return false;
        }

        // Atomic CAS: Admin can only cancel a currently pending and non-expired order.
        var filter = Builders<Payment>.Filter.And(
            idFilter,
            PendingStatusFilter(),
            NotPastDueFilter(utcNow));

        var update = Builders<Payment>.Update
            .Set(p => p.Status, PaymentStatus.Cancelled)
            .Set(p => p.Note, note ?? "Hủy đơn bởi Admin");

        var result = await _context.Payments.UpdateOneAsync(filter, update);
        return result.ModifiedCount > 0;
    }

    public async Task<(List<Payment> Items, long TotalCount)> GetOrdersAsync(int page, int limit, string? search = null, string? status = null)
    {
        var filterBuilder = Builders<Payment>.Filter;
        var filters = new List<FilterDefinition<Payment>>();

        if (!string.IsNullOrWhiteSpace(status) && !string.Equals(status, "all", StringComparison.OrdinalIgnoreCase))
        {
            var cleanStatus = status.Trim().ToLowerInvariant();
            if (PaymentStatus.IsPending(cleanStatus))
                filters.Add(filterBuilder.In(p => p.Status, PaymentStatus.PendingValues));
            else if (PaymentStatus.IsSuccess(cleanStatus))
                filters.Add(filterBuilder.In(p => p.Status, new[] { PaymentStatus.Paid, PaymentStatus.LegacyPaid }));
            else if (PaymentStatus.IsCancelled(cleanStatus))
                filters.Add(filterBuilder.In(p => p.Status, new[] { PaymentStatus.Cancelled, PaymentStatus.LegacyCancelled }));
            else if (PaymentStatus.IsFailed(cleanStatus))
                filters.Add(filterBuilder.In(p => p.Status, new[] { PaymentStatus.Failed, PaymentStatus.LegacyFailed }));
            else
                filters.Add(filterBuilder.Eq(p => p.Status, cleanStatus));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var cleanSearch = search.Trim();
            var regex = new BsonRegularExpression(Regex.Escape(cleanSearch), "i");

            var searchConditions = new List<FilterDefinition<Payment>>
            {
                filterBuilder.Regex(p => p.Username, regex),
                filterBuilder.Regex(p => p.UserEmail, regex),
                filterBuilder.Regex(p => p.ItemKey, regex),
                filterBuilder.Regex(p => p.ItemName, regex)
            };

            if (long.TryParse(cleanSearch, out var code))
            {
                searchConditions.Add(filterBuilder.Eq(p => p.OrderCode, code));
            }

            filters.Add(filterBuilder.Or(searchConditions));
        }

        var filter = filters.Count > 0 ? filterBuilder.And(filters) : filterBuilder.Empty;

        var totalCount = await _context.Payments.CountDocumentsAsync(filter);
        var skip = Math.Max(0, (page - 1) * limit);

        var items = await _context.Payments
            .Find(filter)
            .SortByDescending(p => p.CreatedAt)
            .Skip(skip)
            .Limit(limit)
            .ToListAsync();

        return (items, totalCount);
    }

    public async Task<List<Payment>> GetRecentPaymentsAsync(int limit)
    {
        return await _context.Payments
            .Find(_ => true)
            .SortByDescending(p => p.CreatedAt)
            .Limit(limit)
            .ToListAsync();
    }

    public async Task<List<Payment>> GetAllPaymentsAsync()
    {
        return await _context.Payments.Find(_ => true).ToListAsync();
    }

    /// <summary>
    /// Computes store revenue and order counts directly inside MongoDB via Aggregation Pipeline ($project + $group)
    /// without loading the Payments collection into application RAM.
    /// </summary>
    public async Task<PaymentAggregateStats> GetStoreStatsAsync()
    {
        var pipeline = new[]
        {
            new BsonDocument("$project", new BsonDocument
            {
                {
                    "normalizedStatus",
                    new BsonDocument("$toLower", new BsonDocument("$ifNull", new BsonArray
                    {
                        "$status",
                        new BsonDocument("$ifNull", new BsonArray { "$Status", "" })
                    }))
                },
                {
                    "effectiveAmount",
                    new BsonDocument("$ifNull", new BsonArray
                    {
                        "$amount",
                        new BsonDocument("$ifNull", new BsonArray { "$Amount", new BsonDecimal128(0m) })
                    })
                }
            }),
            new BsonDocument("$group", new BsonDocument
            {
                { "_id", BsonNull.Value },
                { "totalOrders", new BsonDocument("$sum", 1) },
                {
                    "totalRevenue",
                    new BsonDocument("$sum", new BsonDocument("$cond", new BsonArray
                    {
                        new BsonDocument("$in", new BsonArray { "$normalizedStatus", new BsonArray { "success", "paid" } }),
                        "$effectiveAmount",
                        new BsonDecimal128(0m)
                    }))
                },
                {
                    "successOrders",
                    new BsonDocument("$sum", new BsonDocument("$cond", new BsonArray
                    {
                        new BsonDocument("$in", new BsonArray { "$normalizedStatus", new BsonArray { "success", "paid" } }),
                        1,
                        0
                    }))
                },
                {
                    "pendingOrders",
                    new BsonDocument("$sum", new BsonDocument("$cond", new BsonArray
                    {
                        new BsonDocument("$eq", new BsonArray { "$normalizedStatus", "pending" }),
                        1,
                        0
                    }))
                },
                {
                    "cancelledOrders",
                    new BsonDocument("$sum", new BsonDocument("$cond", new BsonArray
                    {
                        new BsonDocument("$in", new BsonArray { "$normalizedStatus", new BsonArray { "cancel", "cancelled" } }),
                        1,
                        0
                    }))
                },
                {
                    "failedOrders",
                    new BsonDocument("$sum", new BsonDocument("$cond", new BsonArray
                    {
                        new BsonDocument("$eq", new BsonArray { "$normalizedStatus", "failed" }),
                        1,
                        0
                    }))
                }
            })
        };

        var doc = await _context.Payments.Aggregate<BsonDocument>(pipeline).FirstOrDefaultAsync();
        if (doc == null)
        {
            return new PaymentAggregateStats();
        }

        return new PaymentAggregateStats
        {
            TotalRevenue = doc.TryGetValue("totalRevenue", out var rev) ? ToDecimalSafe(rev) : 0m,
            TotalOrders = doc.TryGetValue("totalOrders", out var total) ? total.ToInt64() : 0,
            SuccessOrders = doc.TryGetValue("successOrders", out var succ) ? succ.ToInt64() : 0,
            PendingOrders = doc.TryGetValue("pendingOrders", out var pend) ? pend.ToInt64() : 0,
            CancelledOrders = doc.TryGetValue("cancelledOrders", out var canc) ? canc.ToInt64() : 0,
            FailedOrders = doc.TryGetValue("failedOrders", out var fail) ? fail.ToInt64() : 0
        };
    }

    private static decimal ToDecimalSafe(BsonValue value) => value.BsonType switch
    {
        BsonType.Decimal128 => Decimal128.ToDecimal(value.AsDecimal128),
        BsonType.Int32 => value.AsInt32,
        BsonType.Int64 => value.AsInt64,
        BsonType.Double => Convert.ToDecimal(value.AsDouble),
        _ => 0m
    };
}
