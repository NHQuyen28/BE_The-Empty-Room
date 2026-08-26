using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Repositories;

public class UserPaidItemRepository : IUserPaidItemRepository
{
    private readonly MongoDbContext _context;

    public UserPaidItemRepository(MongoDbContext context) => _context = context;

    public async Task<bool> ExistsAsync(string userId, string paidItemId)
    {
        return await _context.UserPaidItems
            .Find(item => item.UserId == userId && item.PaidItemId == paidItemId)
            .AnyAsync();
    }

    public async Task<HashSet<string>> GetOwnedItemIdsAsync(string userId)
    {
        var items = await _context.UserPaidItems
            .Find(item => item.UserId == userId)
            .Project(item => item.PaidItemId)
            .ToListAsync();
        return items.ToHashSet();
    }

    public async Task<bool> GrantAsync(string userId, string paidItemId, long orderCode)
    {
        try
        {
            await _context.UserPaidItems.InsertOneAsync(new UserPaidItem
            {
                UserId = userId,
                PaidItemId = paidItemId,
                OrderCode = orderCode
            });
            return true;
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return true;
        }
    }
}