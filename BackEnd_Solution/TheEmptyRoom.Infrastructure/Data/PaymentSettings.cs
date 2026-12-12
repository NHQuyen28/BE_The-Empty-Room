namespace TheEmptyRoom.Infrastructure.Data;

public class PaymentSettings
{
    public const string SectionName = "PaymentSettings";

    public int SweepIntervalSeconds { get; set; } = 15;
    public int PendingDurationMinutes { get; set; } = 5;
    public string FrontendOrigin { get; set; } = string.Empty;

    public TimeSpan GetSweepInterval() => TimeSpan.FromSeconds(Math.Clamp(SweepIntervalSeconds, 5, 300));
    public TimeSpan GetPendingDuration() => TimeSpan.FromMinutes(Math.Clamp(PendingDurationMinutes, 1, 60));
}

