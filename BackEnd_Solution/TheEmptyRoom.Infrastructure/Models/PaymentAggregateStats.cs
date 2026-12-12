namespace TheEmptyRoom.Infrastructure.Models;

public static class StoreCacheKeys
{
    public const string ActiveSkins = "ter_active_skins";
    public const string AdminStoreStats = "ter_admin_store_stats";
}

public class PaymentAggregateStats
{
    public decimal TotalRevenue { get; set; }
    public long TotalOrders { get; set; }
    public long SuccessOrders { get; set; }
    public long PendingOrders { get; set; }
    public long CancelledOrders { get; set; }
    public long FailedOrders { get; set; }
}
