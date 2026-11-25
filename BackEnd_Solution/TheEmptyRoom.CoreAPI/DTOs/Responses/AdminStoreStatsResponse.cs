namespace TheEmptyRoom.CoreAPI.DTOs.Responses;

public class AdminStoreStatsResponse
{
    public decimal TotalRevenue { get; set; }
    public long TotalOrders { get; set; }
    public long ActiveSkinsCount { get; set; }
    public long TotalSkinsCount { get; set; }
}
