namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface IUserPaidItemRepository
{
    Task<bool> ExistsAsync(string userId, string paidItemId);
    Task<HashSet<string>> GetOwnedItemIdsAsync(string userId);
    Task<bool> GrantAsync(string userId, string paidItemId, long orderCode);
}