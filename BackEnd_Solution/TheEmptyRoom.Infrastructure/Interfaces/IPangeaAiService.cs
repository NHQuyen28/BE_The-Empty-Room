namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface IPangeaAiService
{
    Task<(string Reply, string ModelUsed)> GenerateReplyAsync(
        string userMessage,
        string? systemPrompt,
        string? modelName,
        IReadOnlyList<(string Role, string Content)>? history,
        double temperature = 0.7,
        int maxOutputTokens = 250,
        CancellationToken cancellationToken = default);
}
