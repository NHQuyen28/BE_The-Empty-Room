namespace TheEmptyRoom.Infrastructure.Data;

public class EmailSettings
{
    public const string SectionName = "EmailSettings";

    public string SenderName { get; set; } = "The Empty Room Security";
    public string GoogleScriptUrl { get; set; } = string.Empty;
    public string GoogleScriptSecret { get; set; } = string.Empty;
}

