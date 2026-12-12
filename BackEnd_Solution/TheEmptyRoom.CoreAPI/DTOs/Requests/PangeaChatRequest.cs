using System.ComponentModel.DataAnnotations;

namespace TheEmptyRoom.CoreAPI.DTOs.Requests;

public class PangeaChatTurnDto
{
    public string Role { get; set; } = "user";
    public string Content { get; set; } = string.Empty;
}

public class PangeaChatRequest
{
    [Required(ErrorMessage = "UserMessage is required.")]
    [StringLength(1000, ErrorMessage = "UserMessage must not exceed 1000 characters.")]
    public string UserMessage { get; set; } = string.Empty;

    /// <summary>
    /// Ignored by server (Server-Authoritative preset prevents prompt injection). Retained for DTO compatibility.
    /// </summary>
    public string? SystemPrompt { get; set; }

    /// <summary>
    /// Restricted strictly to server-configured AllowedModels allowlist.
    /// </summary>
    public string? ModelName { get; set; }

    public List<PangeaChatTurnDto>? History { get; set; }
    public double Temperature { get; set; } = 0.7;
    public int MaxOutputTokens { get; set; } = 250;
}
