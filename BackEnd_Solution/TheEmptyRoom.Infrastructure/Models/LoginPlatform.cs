namespace TheEmptyRoom.Infrastructure.Models;

/// <summary>
/// Supported login platforms for concurrent session tracking.
/// </summary>
public static class LoginPlatform
{
    public const string Web = "web";
    public const string Game = "game";

    /// <summary>
    /// Normalizes a platform string (defaults to "web" when null/whitespace) and validates it.
    /// </summary>
    public static string Normalize(string? platform)
    {
        if (string.IsNullOrWhiteSpace(platform))
        {
            return Web;
        }

        var normalized = platform.Trim().ToLowerInvariant();
        if (normalized != Web && normalized != Game)
        {
            throw new ArgumentException($"Invalid platform '{platform}'. Allowed values are 'web' or 'game'.", nameof(platform));
        }

        return normalized;
    }
}
