using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public sealed class SkinCatalogUpdate
{
    public string? Name { get; set; }
    public string? Category { get; set; }
    public decimal? Price { get; set; }
    public string? Description { get; set; }
    public string? ImageUrl { get; set; }
    public List<string>? ImageUrls { get; set; }
    public string? ImagePlaceholderText { get; set; }
    public string? Status { get; set; }
    public int? SortOrder { get; set; }
}

public interface ISkinRepository
{
    Task<List<Skin>> GetAllAsync();
    Task<List<Skin>> GetActiveAsync();
    Task<(List<Skin> Items, long TotalCount)> GetPagedAsync(string? status = null, string? search = null, int page = 1, int limit = 50);
    Task<(long ActiveCount, long TotalCount)> GetSkinCountsAsync();
    Task<Skin?> GetByIdAsync(string id);
    Task<Skin?> GetByKeyAsync(string itemKey, IClientSessionHandle? session = null);
    Task<Skin> CreateAsync(Skin skin);
    Task<Skin?> UpdateCatalogFieldsAsync(string id, SkinCatalogUpdate update);
    Task<bool> UpdateStatusAsync(string id, string status, DateTime updatedAt);
    Task DeleteAsync(string id);
    Task IncrementSalesAsync(string itemKey, decimal amount, IClientSessionHandle? session = null);
}
