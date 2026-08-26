using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Repositories;

public class PaidItemRepository : IPaidItemRepository
{
    private readonly MongoDbContext _context;

    public PaidItemRepository(MongoDbContext context) => _context = context;

    public async Task<List<PaidItem>> GetActiveAsync()
    {
        return await _context.PaidItems
            .Find(item => item.Active)
            .SortBy(item => item.Name)
            .ToListAsync();
    }

    public async Task<PaidItem?> GetActiveByKeyAsync(string itemKey)
    {
        return await _context.PaidItems
            .Find(item => item.ItemKey == itemKey && item.Active)
            .FirstOrDefaultAsync();
    }
}