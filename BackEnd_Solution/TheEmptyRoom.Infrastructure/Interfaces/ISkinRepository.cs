using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface ISkinRepository
{
    Task<List<Skin>> GetAllAsync();
    Task<List<Skin>> GetActiveAsync();
    Task<Skin?> GetByIdAsync(string id);
    Task<Skin?> GetByKeyAsync(string itemKey, IClientSessionHandle? session = null);
    Task<Skin> CreateAsync(Skin skin);
    Task UpdateAsync(Skin skin);
    Task DeleteAsync(string id);
    Task IncrementSalesAsync(string itemKey, decimal amount, IClientSessionHandle? session = null);
}
