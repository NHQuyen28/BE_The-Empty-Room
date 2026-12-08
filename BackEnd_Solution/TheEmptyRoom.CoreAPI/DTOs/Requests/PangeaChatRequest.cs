using System.ComponentModel.DataAnnotations;

namespace TheEmptyRoom.CoreAPI.DTOs.Requests;

public class PangeaChatTurnDto
{
    public string Role { get; set; } = "user";
    public string Content { get; set; } = string.Empty;
}

public class PangeaChatRequest
{
    [Required]
    public string UserMessage { get; set; } = string.Empty;

    public string? SystemPrompt { get; set; }
    public string? ModelName { get; set; }
    public List<PangeaChatTurnDto>? History { get; set; }
    public double Temperature { get; set; } = 0.7;
    public int MaxOutputTokens { get; set; } = 250;
}
