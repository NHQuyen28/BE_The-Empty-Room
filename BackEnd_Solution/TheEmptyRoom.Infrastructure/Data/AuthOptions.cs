namespace TheEmptyRoom.Infrastructure.Data;

public class AuthOptions
{
    public const string SectionName = "AuthOptions";

    public int OtpTtlMinutes { get; set; } = 10;
    public int MaxOtpAttempts { get; set; } = 5;
    public int OtpResendCooldownSeconds { get; set; } = 60;
    public double OnlineTtlMinutes { get; set; } = 1.5; // 90 seconds default
    public int SsoCodeTtlSeconds { get; set; } = 60;

    public TimeSpan OtpTtl => TimeSpan.FromMinutes(OtpTtlMinutes > 0 ? OtpTtlMinutes : 10);
    public TimeSpan OtpResendCooldown => TimeSpan.FromSeconds(OtpResendCooldownSeconds >= 0 ? OtpResendCooldownSeconds : 60);
    public TimeSpan OnlineTtl => TimeSpan.FromMinutes(OnlineTtlMinutes > 0 ? OnlineTtlMinutes : 1.5);
    public TimeSpan SsoCodeTtl => TimeSpan.FromSeconds(SsoCodeTtlSeconds > 0 ? SsoCodeTtlSeconds : 60);
    public int EffectiveMaxOtpAttempts => MaxOtpAttempts > 0 ? MaxOtpAttempts : 5;
}

