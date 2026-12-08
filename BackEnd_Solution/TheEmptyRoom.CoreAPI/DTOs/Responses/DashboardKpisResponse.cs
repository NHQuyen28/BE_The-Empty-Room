namespace TheEmptyRoom.CoreAPI.DTOs.Responses;

public class OrderStatusCountDto
{
    public long Total { get; set; }
    public long Success { get; set; }
    public long Pending { get; set; }
    public long Cancel { get; set; }
    public long Failed { get; set; }
}

public class DashboardKpisResponse
{
    public decimal TotalRevenue { get; set; }
    public long TotalUsers { get; set; }
    public long PayingUsersCount { get; set; }
    public decimal Arppu { get; set; }
    public double PayingRate { get; set; }
    public OrderStatusCountDto OrderStats { get; set; } = new();
}
