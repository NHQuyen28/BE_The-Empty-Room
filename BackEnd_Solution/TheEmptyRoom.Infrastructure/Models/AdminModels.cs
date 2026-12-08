namespace TheEmptyRoom.Infrastructure.Models;

public class OrderStatusCountModel
{
    public long Total { get; set; }
    public long Success { get; set; }
    public long Pending { get; set; }
    public long Cancel { get; set; }
    public long Failed { get; set; }
}

public class DashboardKpisModel
{
    public decimal TotalRevenue { get; set; }
    public long TotalUsers { get; set; }
    public long PayingUsersCount { get; set; }
    public decimal Arppu { get; set; }
    public double PayingRate { get; set; }
    public OrderStatusCountModel OrderStats { get; set; } = new();
}

public class DailyChartPointModel
{
    public string Date { get; set; } = string.Empty;
    public decimal Revenue { get; set; }
    public int NewUsers { get; set; }
}

public class DashboardChartsModel
{
    public List<DailyChartPointModel> DailyData { get; set; } = new();
}

public class RecentActivityModel
{
    public string Id { get; set; } = string.Empty;
    public string Type { get; set; } = "system"; // order, user, system
    public string Actor { get; set; } = string.Empty;
    public string? ActorEmail { get; set; }
    public string Action { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    public decimal? Amount { get; set; }
    public string? PaymentStatus { get; set; }
    public string StatusText { get; set; } = string.Empty;
    public string StatusType { get; set; } = "info"; // success, pending, danger, info, warning
    public DateTime Timestamp { get; set; }
    public string? TargetRoute { get; set; }
    public string? TargetLabel { get; set; }
}
