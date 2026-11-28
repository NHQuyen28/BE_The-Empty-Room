namespace TheEmptyRoom.Infrastructure.Data;

public class GeminiSettings
{
    public const string SectionName = "GeminiSettings";

    public string ApiKey { get; set; } = string.Empty;
    public string DefaultModel { get; set; } = "gemini-flash-lite-latest";
    public int TimeoutSeconds { get; set; } = 15;
}
