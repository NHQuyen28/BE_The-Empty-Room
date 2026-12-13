namespace TheEmptyRoom.CoreAPI.DTOs.Responses;

public class AdminStoreStatsResponse
{
    public decimal TotalRevenue { get; set; }
    public long TotalOrders { get; set; }
    public long SuccessOrders { get; set; }
    public long PendingOrders { get; set; }
    public long CancelledOrders { get; set; }
    public long FailedOrders { get; set; }
    public long ActiveSkinsCount { get; set; }
    public long TotalSkinsCount { get; set; }
}
