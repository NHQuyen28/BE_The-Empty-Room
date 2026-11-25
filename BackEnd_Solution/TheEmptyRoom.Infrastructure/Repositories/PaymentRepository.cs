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

    public async Task<Payment> CreateAsync(Payment payment)
    {
        await _context.Payments.InsertOneAsync(payment);
        return payment;
    }

    public async Task<Payment?> GetByIdAsync(string id)
    {
        if (!ObjectId.TryParse(id, out _))
            return null;
        return await _context.Payments.Find(p => p.Id == id).FirstOrDefaultAsync();
    }

    public async Task<Payment?> GetByOrderCodeAsync(long orderCode)
    {
        return await _context.Payments
            .Find(payment => payment.OrderCode == orderCode)
            .FirstOrDefaultAsync();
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

    public async Task<bool> MarkPaidAsync(long orderCode, string? reference)
    {
        var filter = Builders<Payment>.Filter.And(
            Builders<Payment>.Filter.Eq(payment => payment.OrderCode, orderCode),
            Builders<Payment>.Filter.Ne(payment => payment.Status, PaymentStatus.Paid),
            Builders<Payment>.Filter.Ne(payment => payment.Status, PaymentStatus.LegacyPaid));

        var update = Builders<Payment>.Update
            .Set(payment => payment.Status, PaymentStatus.Paid)
            .Set(payment => payment.TransactionRef, reference)
            .Set(payment => payment.PaidAt, DateTime.UtcNow);

        var result = await _context.Payments.UpdateOneAsync(filter, update);
        return result.ModifiedCount > 0;
    }

    public async Task<bool> UpdateCheckoutDetailsAsync(long orderCode, string checkoutUrl, string? paymentLinkId, string? qrCode = null)
    {
        var filter = Builders<Payment>.Filter.Eq(payment => payment.OrderCode, orderCode);
        var update = Builders<Payment>.Update
            .Set(payment => payment.CheckoutUrl, checkoutUrl)
            .Set(payment => payment.PaymentLinkId, paymentLinkId);

        if (!string.IsNullOrWhiteSpace(qrCode))
        {
            // If qrCode is provided, update or keep note
            update = update.Set(payment => payment.Note, qrCode);
        }

        var result = await _context.Payments.UpdateOneAsync(filter, update);
        return result.ModifiedCount > 0;
    }

    public async Task<bool> UpdateStatusAsync(long orderCode, string status)
    {
        var filter = Builders<Payment>.Filter.Eq(payment => payment.OrderCode, orderCode);
        var update = Builders<Payment>.Update.Set(payment => payment.Status, status);
        var result = await _context.Payments.UpdateOneAsync(filter, update);
        return result.ModifiedCount > 0;
    }

    public async Task<bool> CancelOrderAsync(string idOrOrderCode, string? note = null)
    {
        FilterDefinition<Payment> filter;
        if (long.TryParse(idOrOrderCode, out var orderCode))
        {
            filter = Builders<Payment>.Filter.Eq(p => p.OrderCode, orderCode);
        }
        else if (ObjectId.TryParse(idOrOrderCode, out _))
        {
            filter = Builders<Payment>.Filter.Eq(p => p.Id, idOrOrderCode);
        }
        else
        {
            return false;
        }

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
}
