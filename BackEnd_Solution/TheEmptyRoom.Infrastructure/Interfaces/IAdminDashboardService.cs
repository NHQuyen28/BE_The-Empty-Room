using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface IAdminDashboardService
{
    Task<DashboardKpisModel> GetKpisAsync();
    Task<DashboardChartsModel> GetChartsAsync(int days = 7);
    Task<List<RecentActivityModel>> GetActivitiesAsync(int limit = 10);
}
