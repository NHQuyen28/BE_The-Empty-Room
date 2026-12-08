using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.Infrastructure.Interfaces;

namespace TheEmptyRoom.CoreAPI.Controllers;

[ApiController]
[Authorize(Roles = "admin,ADMIN")]
[Route("api/admin/dashboard")]
public class AdminDashboardController : ControllerBase
{
    private readonly IAdminDashboardService _dashboardService;

    public AdminDashboardController(IAdminDashboardService dashboardService)
    {
        _dashboardService = dashboardService;
    }

    [HttpGet("kpis")]
    [ProducesResponseType(typeof(ApiResponse<DashboardKpisResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetKpis()
    {
        var model = await _dashboardService.GetKpisAsync();

        var response = new DashboardKpisResponse
        {
            TotalRevenue = model.TotalRevenue,
            TotalUsers = model.TotalUsers,
            PayingUsersCount = model.PayingUsersCount,
            Arppu = model.Arppu,
            PayingRate = model.PayingRate,
            OrderStats = new OrderStatusCountDto
            {
                Total = model.OrderStats.Total,
                Success = model.OrderStats.Success,
                Pending = model.OrderStats.Pending,
                Cancel = model.OrderStats.Cancel,
                Failed = model.OrderStats.Failed
            }
        };

        return Ok(ApiResponse<DashboardKpisResponse>.Ok(response, "KPIs retrieved successfully."));
    }

    [HttpGet("charts")]
    [ProducesResponseType(typeof(ApiResponse<DashboardChartsResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetCharts([FromQuery] int days = 7)
    {
        var model = await _dashboardService.GetChartsAsync(days);

        var response = new DashboardChartsResponse
        {
            DailyData = model.DailyData.Select(d => new DailyChartPointDto
            {
                Date = d.Date,
                Revenue = d.Revenue,
                NewUsers = d.NewUsers
            }).ToList()
        };

        return Ok(ApiResponse<DashboardChartsResponse>.Ok(response, "Chart data retrieved successfully."));
    }

    [HttpGet("activities")]
    [ProducesResponseType(typeof(ApiResponse<List<RecentActivityResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetActivities([FromQuery] int limit = 10)
    {
        if (limit <= 0 || limit > 100) limit = 10;
        var models = await _dashboardService.GetActivitiesAsync(limit);

        var response = models.Select(m => new RecentActivityResponse
        {
            Id = m.Id,
            Type = m.Type,
            Actor = m.Actor,
            ActorEmail = m.ActorEmail,
            Action = m.Action,
            Detail = m.Detail,
            Amount = m.Amount,
            PaymentStatus = m.PaymentStatus,
            StatusText = m.StatusText,
            StatusType = m.StatusType,
            Timestamp = m.Timestamp,
            TargetRoute = m.TargetRoute,
            TargetLabel = m.TargetLabel
        }).ToList();

        return Ok(ApiResponse<List<RecentActivityResponse>>.Ok(response, "Recent activities retrieved successfully."));
    }
}
