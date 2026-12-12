using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Repositories;

public class PaymentReconciliationRepository : IPaymentReconciliationRepository
{
    private readonly MongoDbContext _context;

    public PaymentReconciliationRepository(MongoDbContext context)
    {
        _context = context;
    }

    public async Task<PaymentReconciliation> CreateAsync(PaymentReconciliation record)
    {
        if (record.CreatedAt == default)
            record.CreatedAt = DateTime.UtcNow;

        await _context.PaymentReconciliations.InsertOneAsync(record);
        return record;
    }

    public async Task<List<PaymentReconciliation>> GetPendingReviewsAsync(int limit = 50)
    {
        var safeLimit = Math.Clamp(limit, 1, 200);
        return await _context.PaymentReconciliations
            .Find(r => r.NeedsManualReview)
            .Sort(Builders<PaymentReconciliation>.Sort.Descending(r => r.CreatedAt).Descending(r => r.Id))
            .Limit(safeLimit)
            .ToListAsync();
    }
}

