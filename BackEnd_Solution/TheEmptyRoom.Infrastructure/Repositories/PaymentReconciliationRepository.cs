using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Repositories;

public class PaymentReconciliationRepository : IPaymentReconciliationRepository
{
    private readonly MongoDbContext _context;

    private static readonly SortDefinition<PaymentReconciliation> DefaultSort = Builders<PaymentReconciliation>.Sort
        .Descending(r => r.CreatedAt)
        .Descending(r => r.Id);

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

    public async Task<PaymentReconciliation?> GetByIdAsync(string id, IClientSessionHandle? session = null)
    {
        if (!ObjectId.TryParse(id, out _))
            return null;

        var filter = Builders<PaymentReconciliation>.Filter.Eq(r => r.Id, id);
        var query = session is not null
            ? _context.PaymentReconciliations.Find(session, filter)
            : _context.PaymentReconciliations.Find(filter);
        return await query.FirstOrDefaultAsync();
    }

    public async Task<List<PaymentReconciliation>> GetPendingReviewsAsync(int limit = 50)
    {
        var safeLimit = Math.Clamp(limit, 1, 200);
        return await _context.PaymentReconciliations
            .Find(r => r.NeedsManualReview)
            .Sort(DefaultSort)
            .Limit(safeLimit)
            .ToListAsync();
    }

    public async Task<(List<PaymentReconciliation> Items, long TotalCount, long PendingReviewCount)> GetPagedAsync(
        bool? needsManualReview = null,
        string? search = null,
        int page = 1,
        int limit = 20)
    {
        var safePage = Math.Max(1, page);
        var safeLimit = Math.Clamp(limit, 1, 100);

        var fb = Builders<PaymentReconciliation>.Filter;
        var filters = new List<FilterDefinition<PaymentReconciliation>>();

        if (needsManualReview.HasValue)
        {
            filters.Add(fb.Eq(r => r.NeedsManualReview, needsManualReview.Value));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var clean = search.Trim();
            var regex = new BsonRegularExpression(Regex.Escape(clean), "i");
            var searchFilters = new List<FilterDefinition<PaymentReconciliation>>
            {
                fb.Regex(r => r.UserId, regex),
                fb.Regex(r => r.ItemKey, regex),
                fb.Regex(r => r.WebhookPayloadSummary, regex)
            };

            if (long.TryParse(clean, out var parsedOrderCode))
            {
                searchFilters.Add(fb.Eq(r => r.OrderCode, parsedOrderCode));
            }

            filters.Add(fb.Or(searchFilters));
        }

        var filter = filters.Count > 0 ? fb.And(filters) : fb.Empty;
        var totalCount = await _context.PaymentReconciliations.CountDocumentsAsync(filter);
        var pendingReviewCount = await _context.PaymentReconciliations.CountDocumentsAsync(r => r.NeedsManualReview);
        var items = await _context.PaymentReconciliations
            .Find(filter)
            .Sort(DefaultSort)
            .Skip((safePage - 1) * safeLimit)
            .Limit(safeLimit)
            .ToListAsync();

        return (items, totalCount, pendingReviewCount);
    }

    /// <summary>
    /// Atomically transitions a reconciliation record from NeedsManualReview=true -> false.
    /// Returns null if the record does not exist or has already been resolved concurrently.
    /// </summary>
    public async Task<PaymentReconciliation?> TryResolveAsync(
        string id,
        string resolutionType,
        string resolutionNote,
        string adminId,
        string adminUsername,
        DateTime resolvedAt,
        IClientSessionHandle? session = null)
    {
        if (!ObjectId.TryParse(id, out _))
            return null;

        var filter = Builders<PaymentReconciliation>.Filter.And(
            Builders<PaymentReconciliation>.Filter.Eq(r => r.Id, id),
            Builders<PaymentReconciliation>.Filter.Eq(r => r.NeedsManualReview, true));

        var update = Builders<PaymentReconciliation>.Update
            .Set(r => r.NeedsManualReview, false)
            .Set(r => r.ResolutionType, resolutionType)
            .Set(r => r.ResolutionNote, resolutionNote)
            .Set(r => r.ResolvedByAdminId, adminId)
            .Set(r => r.ResolvedByAdminUsername, adminUsername)
            .Set(r => r.ResolvedAt, resolvedAt);

        var options = new FindOneAndUpdateOptions<PaymentReconciliation>
        {
            ReturnDocument = ReturnDocument.After
        };

        return session is not null
            ? await _context.PaymentReconciliations.FindOneAndUpdateAsync(session, filter, update, options)
            : await _context.PaymentReconciliations.FindOneAndUpdateAsync(filter, update, options);
    }
}
