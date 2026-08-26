using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface IPaidItemRepository
{
    Task<List<PaidItem>> GetActiveAsync();
    Task<PaidItem?> GetActiveByKeyAsync(string itemKey);
}