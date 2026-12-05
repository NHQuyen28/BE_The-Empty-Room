namespace TheEmptyRoom.Infrastructure.Models;

/// <summary>
/// Supported login platforms for concurrent session tracking.
/// </summary>
public static class LoginPlatform
{
    public const string Web = "web";
    public const string Game = "game";
    public const string Unity = "unity";

    /// <summary>
    /// Normalizes a platform string (defaults to "web" when null/whitespace) and validates it.
    /// Accepts "unity" as an alias for "game".
    /// </summary>
    public static string Normalize(string? platform)
    {
        if (string.IsNullOrWhiteSpace(platform))
        {
            return Web;
        }

        var normalized = platform.Trim().ToLowerInvariant();
        if (normalized == Unity)
        {
            return Game;
        }

        if (normalized != Web && normalized != Game)
        {
            throw new ArgumentException($"Invalid platform '{platform}'. Allowed values are 'web', 'game', or 'unity'.", nameof(platform));
        }

        return normalized;
    }
}
