using Microsoft.Extensions.Caching.Memory;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Services;

public class AdminDashboardService : IAdminDashboardService
{
    private const string VietnamTimeZoneOffset = "+07:00";
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    private readonly IPaymentRepository _paymentRepository;
    private readonly IUserRepository _userRepository;
    private readonly IMemoryCache? _cache;

    public AdminDashboardService(
        IPaymentRepository paymentRepository,
        IUserRepository userRepository,
        IMemoryCache? cache = null)
    {
        _paymentRepository = paymentRepository;
        _userRepository = userRepository;
        _cache = cache;
    }

    public async Task<DashboardKpisModel> GetKpisAsync()
    {
        if (_cache != null)
        {
            return await _cache.GetOrCreateAsync(StoreCacheKeys.AdminDashboardKpis, async entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(45);
                return await ComputeKpisFromDbAsync();
            }) ?? new DashboardKpisModel();
        }

        return await ComputeKpisFromDbAsync();
    }

    private async Task<DashboardKpisModel> ComputeKpisFromDbAsync()
    {
        // Single MongoDB Aggregation Pipeline computes Revenue, PayingUsersCount ($addToSet on success orders),
        // and OrderStats from the exact same source of truth (zero Metric Drift, zero full-collection RAM scan).
        var paymentStats = await _paymentRepository.GetStoreStatsAsync();
        // Excludes unverified PENDING accounts and Admin accounts from player KPI denominator.
        var totalUsers = await _userRepository.GetActiveNonAdminUsersCountAsync();

        var totalRevenue = paymentStats.TotalRevenue;
        var payingUsers = paymentStats.PayingUsersCount;

        var arppu = payingUsers > 0 ? Math.Round(totalRevenue / payingUsers, 2) : 0;
        var payingRate = totalUsers > 0 ? Math.Round((double)payingUsers / totalUsers * 100, 2) : 0;

        return new DashboardKpisModel
        {
            TotalRevenue = totalRevenue,
            TotalUsers = totalUsers,
            PayingUsersCount = payingUsers,
            Arppu = arppu,
            PayingRate = payingRate,
            OrderStats = new OrderStatusCountModel
            {
                Total = paymentStats.TotalOrders,
                Success = paymentStats.SuccessOrders,
                Pending = paymentStats.PendingOrders,
                Cancel = paymentStats.CancelledOrders,
                Failed = paymentStats.FailedOrders
            }
        };
    }

    public async Task<DashboardChartsModel> GetChartsAsync(int days = 7)
    {
        var clampedDays = days <= 0 ? 30 : Math.Clamp(days, 1, 365);
        var cacheKey = $"{StoreCacheKeys.AdminDashboardChartsPrefix}{clampedDays}";

        if (_cache != null)
        {
            return await _cache.GetOrCreateAsync(cacheKey, async entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(60);
                return await ComputeChartsFromDbAsync(clampedDays);
            }) ?? new DashboardChartsModel();
        }

        return await ComputeChartsFromDbAsync(clampedDays);
    }

    private async Task<DashboardChartsModel> ComputeChartsFromDbAsync(int clampedDays)
    {
        // Bucket strictly by Vietnam local date (UTC+7) so orders between 00:00–06:59 VN time belong to the right day.
        var todayVnDate = DateTimeOffset.UtcNow.ToOffset(VietnamOffset).Date;
        var startVnDate = todayVnDate.AddDays(-(clampedDays - 1));
        var startUtc = new DateTimeOffset(startVnDate, VietnamOffset).UtcDateTime;

        var dailyRevenue = await _paymentRepository.GetDailyRevenueAsync(startUtc, VietnamTimeZoneOffset);
        var dailyUsers = await _userRepository.GetDailyNewUsersAsync(startUtc, VietnamTimeZoneOffset);

        var dailyPoints = new List<DailyChartPointModel>(clampedDays);
        for (var date = startVnDate; date <= todayVnDate; date = date.AddDays(1))
        {
            var dateStr = date.ToString("yyyy-MM-dd");
            dailyPoints.Add(new DailyChartPointModel
            {
                Date = dateStr,
                Revenue = dailyRevenue.GetValueOrDefault(dateStr, 0m),
                NewUsers = (int)dailyUsers.GetValueOrDefault(dateStr, 0L)
            });
        }

        return new DashboardChartsModel
        {
            DailyData = dailyPoints
        };
    }

    public async Task<List<RecentActivityModel>> GetActivitiesAsync(int limit = 10)
    {
        var safeLimit = Math.Clamp(limit, 1, 100);
        var recentPayments = await _paymentRepository.GetRecentPaymentsAsync(safeLimit);
        var recentUsers = await _userRepository.GetRecentUsersAsync(safeLimit);

        var activities = new List<RecentActivityModel>(recentPayments.Count + recentUsers.Count);

        foreach (var payment in recentPayments)
        {
            var isSuccess = PaymentStatus.IsSuccess(payment.Status);
            var isCancel = PaymentStatus.IsCancelled(payment.Status);
            var isFailed = PaymentStatus.IsFailed(payment.Status);

            string action;
            string detail;
            string statusText;
            string statusType;

            if (isSuccess)
            {
                action = $"Mua skin {payment.ItemName}";
                detail = $"Giao dịch #{payment.OrderCode} hoàn tất thành công";
                statusText = "Thành công";
                statusType = "success";
            }
            else if (isCancel)
            {
                action = $"Hủy đơn skin {payment.ItemName}";
                detail = $"Đơn hàng #{payment.OrderCode} đã bị admin hủy";
                statusText = "Đã hủy";
                statusType = "warning";
            }
            else if (isFailed)
            {
                action = $"Giao dịch thất bại skin {payment.ItemName}";
                detail = string.IsNullOrWhiteSpace(payment.Note)
                    ? $"Đơn hàng #{payment.OrderCode} thanh toán thất bại"
                    : $"Đơn hàng #{payment.OrderCode}: {payment.Note}";
                statusText = "Thất bại";
                statusType = "danger";
            }
            else
            {
                action = $"Tạo đơn skin {payment.ItemName}";
                detail = $"Chờ thanh toán #{payment.OrderCode}";
                statusText = "Đang xử lý";
                statusType = "pending";
            }

            activities.Add(new RecentActivityModel
            {
                Id = payment.Id ?? payment.OrderCode.ToString(),
                Type = "order",
                Actor = string.IsNullOrWhiteSpace(payment.Username) ? "Người chơi" : payment.Username,
                ActorEmail = payment.UserEmail,
                Action = action,
                Detail = detail,
                Amount = payment.Amount,
                PaymentStatus = payment.Status,
                StatusText = statusText,
                StatusType = statusType,
                Timestamp = payment.PaidAt ?? payment.CreatedAt,
                TargetRoute = "/admin/store/orders",
                TargetLabel = "Xem đơn"
            });
        }

        foreach (var user in recentUsers)
        {
            string statusText;
            string statusType;

            if (user.Status == "ACTIVE")
            {
                statusText = "Hoạt động";
                statusType = "success";
            }
            else if (user.Status == "BANNED")
            {
                statusText = "Bị khóa";
                statusType = "danger";
            }
            else
            {
                statusText = "Chờ kích hoạt";
                statusType = "warning";
            }

            activities.Add(new RecentActivityModel
            {
                Id = user.Id ?? user.Username,
                Type = "user",
                Actor = user.DisplayName ?? user.Username,
                ActorEmail = user.Email,
                Action = "Đăng ký tài khoản",
                Detail = $"Người chơi {user.Username} đã gia nhập thế giới TER",
                StatusText = statusText,
                StatusType = statusType,
                Timestamp = user.CreatedAt,
                TargetRoute = "/admin/users",
                TargetLabel = "Xem hồ sơ"
            });
        }

        return activities
            .OrderByDescending(a => a.Timestamp)
            .ThenByDescending(a => a.Id, StringComparer.Ordinal)
            .Take(safeLimit)
            .ToList();
    }
}
