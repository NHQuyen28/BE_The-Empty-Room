namespace TheEmptyRoom.CoreAPI.DTOs.Responses;

public class DailyChartPointDto
{
    public string Date { get; set; } = string.Empty; // YYYY-MM-DD
    public decimal Revenue { get; set; }
    public int NewUsers { get; set; }
}

public class DashboardChartsResponse
{
    public List<DailyChartPointDto> DailyData { get; set; } = new();
}
