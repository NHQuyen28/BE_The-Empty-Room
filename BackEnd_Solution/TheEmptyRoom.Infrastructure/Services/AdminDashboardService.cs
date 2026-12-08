using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Services;

public class AdminDashboardService : IAdminDashboardService
{
    private readonly IPaymentRepository _paymentRepository;
    private readonly IUserRepository _userRepository;

    public AdminDashboardService(
        IPaymentRepository paymentRepository,
        IUserRepository userRepository)
    {
        _paymentRepository = paymentRepository;
        _userRepository = userRepository;
    }

    public async Task<DashboardKpisModel> GetKpisAsync()
    {
        await _paymentRepository.ExpirePendingPaymentsAsync(DateTime.UtcNow);
        var allPayments = await _paymentRepository.GetAllPaymentsAsync();
        var totalUsers = await _userRepository.GetTotalUsersCountAsync();
        var payingUsers = await _userRepository.GetPayingUsersCountAsync();

        decimal totalRevenue = 0;
        long totalOrders = allPayments.Count;
        long successOrders = 0;
        long pendingOrders = 0;
        long cancelOrders = 0;
        long failedOrders = 0;

        foreach (var payment in allPayments)
        {
            if (PaymentStatus.IsSuccess(payment.Status))
            {
                totalRevenue += payment.Amount;
                successOrders++;
            }
            else if (PaymentStatus.IsPending(payment.Status))
            {
                pendingOrders++;
            }
            else if (PaymentStatus.IsCancelled(payment.Status))
            {
                cancelOrders++;
            }
            else if (PaymentStatus.IsFailed(payment.Status))
            {
                failedOrders++;
            }
        }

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
                Total = totalOrders,
                Success = successOrders,
                Pending = pendingOrders,
                Cancel = cancelOrders,
                Failed = failedOrders
            }
        };
    }

    public async Task<DashboardChartsModel> GetChartsAsync(int days = 7)
    {
        var allPayments = await _paymentRepository.GetAllPaymentsAsync();
        var allUsers = await _userRepository.GetAllAsync();

        var today = DateTime.UtcNow.Date;
        DateTime startDate;

        if (days > 0)
        {
            var clampedDays = Math.Min(days, 365);
            startDate = today.AddDays(-(clampedDays - 1));
        }
        else
        {
            var dates = allPayments.Select(p => (p.PaidAt ?? p.CreatedAt).Date)
                .Concat(allUsers.Select(u => u.CreatedAt.Date))
                .Where(d => d <= today)
                .ToList();

            startDate = dates.Count > 0 ? dates.Min() : today.AddDays(-6);
            if ((today - startDate).TotalDays > 364)
            {
                startDate = today.AddDays(-364);
            }
        }

        var dailyPoints = new List<DailyChartPointModel>();

        for (var date = startDate; date <= today; date = date.AddDays(1))
        {
            var nextDate = date.AddDays(1);
            var dateStr = date.ToString("yyyy-MM-dd");

            var dayRevenue = allPayments
                .Where(p => PaymentStatus.IsSuccess(p.Status) && (p.PaidAt ?? p.CreatedAt) >= date && (p.PaidAt ?? p.CreatedAt) < nextDate)
                .Sum(p => p.Amount);

            var dayNewUsers = allUsers
                .Count(u => u.CreatedAt >= date && u.CreatedAt < nextDate);

            dailyPoints.Add(new DailyChartPointModel
            {
                Date = dateStr,
                Revenue = dayRevenue,
                NewUsers = dayNewUsers
            });
        }

        return new DashboardChartsModel
        {
            DailyData = dailyPoints
        };
    }

    public async Task<List<RecentActivityModel>> GetActivitiesAsync(int limit = 10)
    {
        await _paymentRepository.ExpirePendingPaymentsAsync(DateTime.UtcNow);
        var recentPayments = await _paymentRepository.GetRecentPaymentsAsync(limit);
        var recentUsers = await _userRepository.GetRecentUsersAsync(limit);

        var activities = new List<RecentActivityModel>();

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
            .Take(limit)
            .ToList();
    }
}
