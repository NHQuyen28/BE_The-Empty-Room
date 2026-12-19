using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Exceptions;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Repositories;

public class RewardTicketRepository : IRewardTicketRepository
{
    private readonly MongoDbContext _context;

    private static readonly SortDefinition<RewardTicket> FifoAvailableSort = Builders<RewardTicket>.Sort
        .Ascending(t => t.CreatedAt)
        .Ascending(t => t.Id);

    private static readonly SortDefinition<RewardTicket> AdminListSort = Builders<RewardTicket>.Sort
        .Descending(t => t.CreatedAt)
        .Descending(t => t.Id);

    public RewardTicketRepository(MongoDbContext context)
    {
        _context = context;
    }

    public async Task<RewardTicket?> GetByIdAsync(string id, IClientSessionHandle? session = null)
    {
        if (!ObjectId.TryParse(id, out _))
            return null;

        var filter = Builders<RewardTicket>.Filter.Eq(t => t.Id, id);
        var query = session is not null
            ? _context.RewardTickets.Find(session, filter)
            : _context.RewardTickets.Find(filter);
        return await query.FirstOrDefaultAsync();
    }

    public async Task<RewardTicket?> GetByCodeAsync(string code, IClientSessionHandle? session = null)
    {
        if (string.IsNullOrWhiteSpace(code))
            return null;

        var normalizedCode = code.Trim().ToUpperInvariant();
        var filter = Builders<RewardTicket>.Filter.Eq(t => t.Code, normalizedCode);
        var query = session is not null
            ? _context.RewardTickets.Find(session, filter)
            : _context.RewardTickets.Find(filter);
        return await query.FirstOrDefaultAsync();
    }

    public async Task<RewardTicket?> GetActiveClaimedByUserAsync(string userId, IClientSessionHandle? session = null)
    {
        if (string.IsNullOrWhiteSpace(userId))
            return null;

        var filter = Builders<RewardTicket>.Filter.And(
            Builders<RewardTicket>.Filter.Eq(t => t.ClaimedByUserId, userId),
            Builders<RewardTicket>.Filter.Eq(t => t.Status, RewardTicketStatus.Claimed));

        var query = session is not null
            ? _context.RewardTickets.Find(session, filter)
            : _context.RewardTickets.Find(filter);
        return await query.FirstOrDefaultAsync();
    }

    public async Task<List<RewardTicket>> GetAllActiveClaimedByUserAsync(string userId, IClientSessionHandle? session = null)
    {
        if (string.IsNullOrWhiteSpace(userId))
            return new List<RewardTicket>();

        var filter = Builders<RewardTicket>.Filter.And(
            Builders<RewardTicket>.Filter.Eq(t => t.ClaimedByUserId, userId),
            Builders<RewardTicket>.Filter.Eq(t => t.Status, RewardTicketStatus.Claimed));

        var query = session is not null
            ? _context.RewardTickets.Find(session, filter)
            : _context.RewardTickets.Find(filter);

        return await query
            .Sort(Builders<RewardTicket>.Sort.Descending(t => t.ClaimedAt).Descending(t => t.Id))
            .ToListAsync();
    }

    public async Task<RewardTicket?> TryTransferOwnershipAsync(
        string? ticketId,
        string? code,
        string fromUserId,
        string fromUsername,
        string toUserId,
        string toUsername,
        DateTime transferredAt,
        IClientSessionHandle? session = null)
    {
        var fb = Builders<RewardTicket>.Filter;
        FilterDefinition<RewardTicket> identityFilter;

        if (!string.IsNullOrWhiteSpace(ticketId) && ObjectId.TryParse(ticketId.Trim(), out _))
        {
            identityFilter = fb.Eq(t => t.Id, ticketId.Trim());
        }
        else if (!string.IsNullOrWhiteSpace(code))
        {
            identityFilter = fb.Eq(t => t.Code, code.Trim().ToUpperInvariant());
        }
        else
        {
            return null;
        }

        var filter = fb.And(
            identityFilter,
            fb.Eq(t => t.Status, RewardTicketStatus.Claimed),
            fb.Eq(t => t.ClaimedByUserId, fromUserId));

        var update = Builders<RewardTicket>.Update
            .Set(t => t.ClaimedByUserId, toUserId)
            .Set(t => t.ClaimedByUsername, toUsername)
            .Set(t => t.ClaimedAt, transferredAt)
            .Set(t => t.LastGiftedByUserId, fromUserId)
            .Set(t => t.LastGiftedByUsername, fromUsername)
            .Set(t => t.LastGiftedAt, transferredAt)
            .Inc(t => t.TransferCount, 1);

        var options = new FindOneAndUpdateOptions<RewardTicket>
        {
            ReturnDocument = ReturnDocument.After
        };

        try
        {
            return session is not null
                ? await _context.RewardTickets.FindOneAndUpdateAsync(session, filter, update, options)
                : await _context.RewardTickets.FindOneAndUpdateAsync(filter, update, options);
        }
        catch (MongoCommandException ex) when (ex.Code == 11000)
        {
            throw new DuplicateActiveTicketClaimException("Recipient already holds an active claimed ticket.", ex);
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Code == 11000 || ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            throw new DuplicateActiveTicketClaimException("Recipient already holds an active claimed ticket.", ex);
        }
    }

    /// <summary>
    /// Atomically claims the oldest AVAILABLE ticket (FIFO) via FindOneAndUpdateAsync.
    /// Relies on partial unique index ux_tickets_active_claimed_by_user to guarantee at-most-one CLAIMED ticket per user.
    /// </summary>
    public async Task<RewardTicket?> TryClaimNextAvailableAsync(string userId, string username)
    {
        var filter = Builders<RewardTicket>.Filter.Eq(t => t.Status, RewardTicketStatus.Available);
        var update = Builders<RewardTicket>.Update
            .Set(t => t.Status, RewardTicketStatus.Claimed)
            .Set(t => t.ClaimedByUserId, userId)
            .Set(t => t.ClaimedByUsername, username)
            .Set(t => t.ClaimedAt, DateTime.UtcNow);

        var options = new FindOneAndUpdateOptions<RewardTicket>
        {
            Sort = FifoAvailableSort,
            ReturnDocument = ReturnDocument.After
        };

        try
        {
            return await _context.RewardTickets.FindOneAndUpdateAsync(filter, update, options);
        }
        catch (MongoCommandException ex) when (ex.Code == 11000)
        {
            throw new DuplicateActiveTicketClaimException("User already holds an active claimed ticket.", ex);
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Code == 11000 || ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            throw new DuplicateActiveTicketClaimException("User already holds an active claimed ticket.", ex);
        }
    }

    /// <summary>
    /// Atomically marks a ticket REDEEMED only if its current status is AVAILABLE or CLAIMED.
    /// Returns null if another concurrent request already redeemed or revoked the ticket.
    /// </summary>
    public async Task<RewardTicket?> TryMarkRedeemedAsync(
        string code,
        string userId,
        string username,
        string itemKey,
        DateTime redeemedAt,
        IClientSessionHandle? session = null)
    {
        var normalizedCode = code.Trim().ToUpperInvariant();
        var normalizedItemKey = itemKey.Trim().ToLowerInvariant();

        // Atomic ownership guard: AVAILABLE tickets can be redeemed by anyone,
        // while CLAIMED tickets can ONLY be redeemed by their current ClaimedByUserId owner.
        var fb = Builders<RewardTicket>.Filter;
        var filter = fb.And(
            fb.Eq(t => t.Code, normalizedCode),
            fb.Or(
                fb.Eq(t => t.Status, RewardTicketStatus.Available),
                fb.And(
                    fb.Eq(t => t.Status, RewardTicketStatus.Claimed),
                    fb.Eq(t => t.ClaimedByUserId, userId))));

        var update = Builders<RewardTicket>.Update
            .Set(t => t.Status, RewardTicketStatus.Redeemed)
            .Set(t => t.RedeemedByUserId, userId)
            .Set(t => t.RedeemedByUsername, username)
            .Set(t => t.RedeemedAt, redeemedAt)
            .Set(t => t.RedeemedItemKey, normalizedItemKey);

        var options = new FindOneAndUpdateOptions<RewardTicket>
        {
            ReturnDocument = ReturnDocument.After
        };

        return session is not null
            ? await _context.RewardTickets.FindOneAndUpdateAsync(session, filter, update, options)
            : await _context.RewardTickets.FindOneAndUpdateAsync(filter, update, options);
    }

    public async Task<RewardTicket> InsertAsync(RewardTicket ticket)
    {
        if (ticket.CreatedAt == default)
            ticket.CreatedAt = DateTime.UtcNow;

        try
        {
            await _context.RewardTickets.InsertOneAsync(ticket);
            return ticket;
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Code == 11000 || ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            throw new DuplicateTicketCodeException($"Ticket code '{ticket.Code}' already exists.", ex);
        }
    }

    public async Task<(List<RewardTicket> Items, long TotalCount)> GetPagedAsync(
        string? status = null,
        string? search = null,
        int page = 1,
        int limit = 20)
    {
        var safePage = Math.Max(1, page);
        var safeLimit = Math.Clamp(limit, 1, 100);

        var filterBuilder = Builders<RewardTicket>.Filter;
        var filters = new List<FilterDefinition<RewardTicket>>();

        if (!string.IsNullOrWhiteSpace(status) &&
            !string.Equals(status.Trim(), "all", StringComparison.OrdinalIgnoreCase))
        {
            var normalizedStatus = status.Trim().ToUpperInvariant();
            filters.Add(filterBuilder.Eq(t => t.Status, normalizedStatus));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var escaped = Regex.Escape(search.Trim());
            var regex = new BsonRegularExpression(escaped, "i");
            filters.Add(filterBuilder.Or(
                filterBuilder.Regex(t => t.Code, regex),
                filterBuilder.Regex(t => t.ClaimedByUsername, regex),
                filterBuilder.Regex(t => t.RedeemedByUsername, regex)));
        }

        var filter = filters.Count > 0 ? filterBuilder.And(filters) : filterBuilder.Empty;
        var totalCount = await _context.RewardTickets.CountDocumentsAsync(filter);
        var items = await _context.RewardTickets
            .Find(filter)
            .Sort(AdminListSort)
            .Skip((safePage - 1) * safeLimit)
            .Limit(safeLimit)
            .ToListAsync();

        return (items, totalCount);
    }

    public async Task<RewardTicketStatusSummary> GetStatusSummaryAsync()
    {
        var pipeline = new[]
        {
            new BsonDocument("$group", new BsonDocument
            {
                { "_id", "$status" },
                { "count", new BsonDocument("$sum", 1) }
            })
        };

        var docs = await _context.RewardTickets.Aggregate<BsonDocument>(pipeline).ToListAsync();
        var summary = new RewardTicketStatusSummary();
        foreach (var doc in docs)
        {
            if (!doc.TryGetValue("_id", out var statusVal) || !statusVal.IsString)
                continue;
            var count = doc.TryGetValue("count", out var countVal) ? countVal.ToInt64() : 0;

            switch (statusVal.AsString.ToUpperInvariant())
            {
                case RewardTicketStatus.Available:
                    summary.Available = count;
                    break;
                case RewardTicketStatus.Claimed:
                    summary.Claimed = count;
                    break;
                case RewardTicketStatus.Redeemed:
                    summary.Redeemed = count;
                    break;
                case RewardTicketStatus.Revoked:
                    summary.Revoked = count;
                    break;
            }
        }

        return summary;
    }

    public async Task<bool> TryRevokeAsync(string id, string? revokedByAdminId = null, DateTime? revokedAt = null, string? revokeReason = null)
    {
        if (!ObjectId.TryParse(id, out _))
            return false;

        var filter = Builders<RewardTicket>.Filter.And(
            Builders<RewardTicket>.Filter.Eq(t => t.Id, id),
            Builders<RewardTicket>.Filter.In(t => t.Status, RewardTicketStatus.RevocableStatuses));

        var update = BuildRevokeUpdate(revokedByAdminId, revokedAt ?? DateTime.UtcNow, revokeReason);
        var result = await _context.RewardTickets.UpdateOneAsync(filter, update);
        return result.ModifiedCount > 0;
    }

    public async Task<long> RevokeManyByIdsAsync(
        IReadOnlyCollection<string> ids,
        string? revokedByAdminId,
        DateTime revokedAt,
        string? revokeReason = null)
    {
        var validIds = ids.Where(id => ObjectId.TryParse(id, out _)).Distinct(StringComparer.Ordinal).ToList();
        if (validIds.Count == 0)
            return 0;

        var filter = Builders<RewardTicket>.Filter.And(
            Builders<RewardTicket>.Filter.In(t => t.Id, validIds),
            Builders<RewardTicket>.Filter.In(t => t.Status, RewardTicketStatus.RevocableStatuses));

        var update = BuildRevokeUpdate(revokedByAdminId, revokedAt, revokeReason);
        var result = await _context.RewardTickets.UpdateManyAsync(filter, update);
        return result.ModifiedCount;
    }

    public async Task<RewardTicketStatusSummary> GetStatusSummaryByIdsAsync(IReadOnlyCollection<string> ids)
    {
        var validObjectIds = ids
            .Where(id => ObjectId.TryParse(id, out _))
            .Distinct(StringComparer.Ordinal)
            .Select(ObjectId.Parse)
            .ToList();

        if (validObjectIds.Count == 0)
            return new RewardTicketStatusSummary();

        var pipeline = new[]
        {
            new BsonDocument("$match", new BsonDocument("_id", new BsonDocument("$in", new BsonArray(validObjectIds)))),
            new BsonDocument("$group", new BsonDocument
            {
                { "_id", "$status" },
                { "count", new BsonDocument("$sum", 1) }
            })
        };

        return await AggregateStatusSummaryAsync(pipeline);
    }

    public async Task<long> RevokeByBatchIdAsync(
        string batchId,
        string? revokedByAdminId,
        DateTime revokedAt,
        string? revokeReason = null)
    {
        if (string.IsNullOrWhiteSpace(batchId))
            return 0;

        var filter = Builders<RewardTicket>.Filter.And(
            Builders<RewardTicket>.Filter.Eq(t => t.BatchId, batchId.Trim()),
            Builders<RewardTicket>.Filter.In(t => t.Status, RewardTicketStatus.RevocableStatuses));

        var update = BuildRevokeUpdate(revokedByAdminId, revokedAt, revokeReason);
        var result = await _context.RewardTickets.UpdateManyAsync(filter, update);
        return result.ModifiedCount;
    }

    public async Task<RewardTicketStatusSummary> GetStatusSummaryByBatchIdAsync(string batchId)
    {
        if (string.IsNullOrWhiteSpace(batchId))
            return new RewardTicketStatusSummary();

        var pipeline = new[]
        {
            new BsonDocument("$match", new BsonDocument("batchId", batchId.Trim())),
            new BsonDocument("$group", new BsonDocument
            {
                { "_id", "$status" },
                { "count", new BsonDocument("$sum", 1) }
            })
        };

        return await AggregateStatusSummaryAsync(pipeline);
    }

    private static UpdateDefinition<RewardTicket> BuildRevokeUpdate(
        string? revokedByAdminId,
        DateTime revokedAt,
        string? revokeReason)
    {
        var update = Builders<RewardTicket>.Update
            .Set(t => t.Status, RewardTicketStatus.Revoked)
            .Set(t => t.RevokedAt, revokedAt);

        if (!string.IsNullOrWhiteSpace(revokedByAdminId))
        {
            update = update.Set(t => t.RevokedByAdminId, revokedByAdminId);
        }

        if (!string.IsNullOrWhiteSpace(revokeReason))
        {
            update = update.Set(t => t.RevokeReason, revokeReason.Trim());
        }

        return update;
    }

    private async Task<RewardTicketStatusSummary> AggregateStatusSummaryAsync(BsonDocument[] pipeline)
    {
        var docs = await _context.RewardTickets.Aggregate<BsonDocument>(pipeline).ToListAsync();
        var summary = new RewardTicketStatusSummary();
        foreach (var doc in docs)
        {
            if (!doc.TryGetValue("_id", out var statusVal) || !statusVal.IsString)
                continue;
            var count = doc.TryGetValue("count", out var countVal) ? countVal.ToInt64() : 0;

            switch (statusVal.AsString.ToUpperInvariant())
            {
                case RewardTicketStatus.Available:
                    summary.Available = count;
                    break;
                case RewardTicketStatus.Claimed:
                    summary.Claimed = count;
                    break;
                case RewardTicketStatus.Redeemed:
                    summary.Redeemed = count;
                    break;
                case RewardTicketStatus.Revoked:
                    summary.Revoked = count;
                    break;
            }
        }

        return summary;
    }
}

