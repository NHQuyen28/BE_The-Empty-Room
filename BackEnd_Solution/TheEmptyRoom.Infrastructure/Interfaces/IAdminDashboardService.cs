using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface IAdminDashboardService
{
    Task<DashboardKpisModel> GetKpisAsync();
    Task<DashboardChartsModel> GetChartsAsync();
    Task<List<RecentActivityModel>> GetActivitiesAsync(int limit = 10);
}
