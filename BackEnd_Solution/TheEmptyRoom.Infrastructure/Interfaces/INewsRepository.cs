using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface INewsRepository
{
    Task<List<NewsPost>> GetPublishedAsync(string? category = null);
    Task<NewsPost?> GetPublishedByIdAndIncrementViewsAsync(string id);
    Task<NewsPost?> GetByIdAsync(string id);
    Task<List<NewsPost>> GetAllAsync(string? category = null, string? status = null, string? search = null);
    Task<(List<NewsPost> Items, long TotalCount)> GetPagedAsync(string? category = null, string? status = null, string? search = null, int page = 1, int limit = 50);
    Task<NewsPost> CreateAsync(NewsPost newsPost);
    Task<bool> UpdateAsync(NewsPost newsPost);
    Task<bool> UpdatePinStatusAsync(string id, bool pinned);
    Task<bool> UpdateStatusAsync(string id, string status);
    Task<bool> DeleteAsync(string id);
}
