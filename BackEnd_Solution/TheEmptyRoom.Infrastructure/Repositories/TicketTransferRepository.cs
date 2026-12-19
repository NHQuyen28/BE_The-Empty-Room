using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Repositories;

public class TicketTransferRepository : ITicketTransferRepository
{
    private readonly MongoDbContext _context;

    private static readonly SortDefinition<TicketTransfer> DefaultSort = Builders<TicketTransfer>.Sort
        .Descending(t => t.TransferredAt)
        .Descending(t => t.Id);

    public TicketTransferRepository(MongoDbContext context)
    {
        _context = context;
    }

    public async Task<TicketTransfer> InsertAsync(TicketTransfer transfer, IClientSessionHandle? session = null)
    {
        if (transfer.TransferredAt == default)
            transfer.TransferredAt = DateTime.UtcNow;

        if (session is not null)
            await _context.TicketTransfers.InsertOneAsync(session, transfer);
        else
            await _context.TicketTransfers.InsertOneAsync(transfer);

        return transfer;
    }

    public async Task<(List<TicketTransfer> Items, long TotalCount)> GetPagedByUserAsync(
        string userId,
        string? type = "all",
        int page = 1,
        int limit = 20)
    {
        var safePage = Math.Max(1, page);
        var safeLimit = Math.Clamp(limit, 1, 50);
        var normalizedType = (type ?? "all").Trim().ToLowerInvariant();

        var fb = Builders<TicketTransfer>.Filter;
        var filter = normalizedType switch
        {
            "sent" => fb.Eq(t => t.FromUserId, userId),
            "received" => fb.Eq(t => t.ToUserId, userId),
            _ => fb.Or(fb.Eq(t => t.FromUserId, userId), fb.Eq(t => t.ToUserId, userId))
        };

        var totalCount = await _context.TicketTransfers.CountDocumentsAsync(filter);
        var items = await _context.TicketTransfers
            .Find(filter)
            .Sort(DefaultSort)
            .Skip((safePage - 1) * safeLimit)
            .Limit(safeLimit)
            .ToListAsync();

        return (items, totalCount);
    }
}

