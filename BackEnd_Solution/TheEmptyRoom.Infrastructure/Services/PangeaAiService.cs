using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Interfaces;

namespace TheEmptyRoom.Infrastructure.Services;

public class PangeaAiService : IPangeaAiService
{
    private const string FallbackModel = "gemini-flash-lite-latest";

    private readonly HttpClient _httpClient;
    private readonly GeminiSettings _settings;
    private readonly ILogger<PangeaAiService> _logger;

    public PangeaAiService(
        HttpClient httpClient,
        IOptions<GeminiSettings> settings,
        ILogger<PangeaAiService> logger)
    {
        _httpClient = httpClient;
        _settings = settings.Value;
        _logger = logger;
    }

    public async Task<(string Reply, string ModelUsed)> GenerateReplyAsync(
        string userMessage,
        string? systemPrompt,
        string? modelName,
        IReadOnlyList<(string Role, string Content)>? history,
        double temperature = 0.7,
        int maxOutputTokens = 250,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_settings.ApiKey))
        {
            throw new InvalidOperationException("Gemini API key is not configured on the server.");
        }

        string primaryModel = !string.IsNullOrWhiteSpace(modelName)
            ? modelName.Trim()
            : (!string.IsNullOrWhiteSpace(_settings.DefaultModel) ? _settings.DefaultModel.Trim() : FallbackModel);

        string payloadJson = BuildGeminiPayloadJson(userMessage, systemPrompt, history, temperature, maxOutputTokens);

        var (success, reply, isNotFound, errorDetail) = await SendToGeminiAsync(primaryModel, payloadJson, cancellationToken);
        if (success)
        {
            return (reply, primaryModel);
        }

        if (isNotFound && !string.Equals(primaryModel, FallbackModel, StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning("Gemini model '{PrimaryModel}' returned 404. Falling back to '{FallbackModel}'.", primaryModel, FallbackModel);
            var fallbackResult = await SendToGeminiAsync(FallbackModel, payloadJson, cancellationToken);
            if (fallbackResult.Success)
            {
                return (fallbackResult.Reply, FallbackModel);
            }
            errorDetail = fallbackResult.ErrorDetail;
        }

        throw new HttpRequestException($"Gemini API request failed: {errorDetail}");
    }

    private async Task<(bool Success, string Reply, bool IsNotFound, string ErrorDetail)> SendToGeminiAsync(
        string model,
        string payloadJson,
        CancellationToken cancellationToken)
    {
        string url = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model)}:generateContent?key={Uri.EscapeDataString(_settings.ApiKey)}";

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(_settings.TimeoutSeconds, 5, 60)));

        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(payloadJson, Encoding.UTF8, "application/json")
        };

        using var response = await _httpClient.SendAsync(request, cts.Token);
        string body = await response.Content.ReadAsStringAsync(cts.Token);

        if (!response.IsSuccessStatusCode)
        {
            bool is404 = response.StatusCode == HttpStatusCode.NotFound ||
                         body.Contains("not found", StringComparison.OrdinalIgnoreCase);
            return (false, string.Empty, is404, $"HTTP {(int)response.StatusCode}: {body}");
        }

        var (reply, finishReason) = ExtractReply(body);
        if (!string.IsNullOrEmpty(finishReason) &&
            !string.Equals(finishReason, "STOP", StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning(
                "Gemini model '{Model}' finished with reason '{FinishReason}' (replyLength={ReplyLength}).",
                model,
                finishReason,
                reply.Length);
        }

        if (string.IsNullOrWhiteSpace(reply))
        {
            reply = "...(Pangea chỉ mỉm cười lặng lẽ trong bóng tối)...";
        }

        return (true, reply, false, string.Empty);
    }

    private static string BuildGeminiPayloadJson(
        string userMessage,
        string? systemPrompt,
        IReadOnlyList<(string Role, string Content)>? history,
        double temperature,
        int maxOutputTokens)
    {
        var turns = new List<(string Role, string Text)>();

        if (history != null)
        {
            int startIdx = Math.Max(0, history.Count - 6);
            for (int i = startIdx; i < history.Count; i++)
            {
                var (rawRole, rawContent) = history[i];
                string role = string.Equals(rawRole, "model", StringComparison.OrdinalIgnoreCase) ? "model" : "user";
                string content = rawContent?.Trim() ?? string.Empty;
                if (string.IsNullOrEmpty(content)) continue;

                if (turns.Count == 0)
                {
                    if (role != "user") continue;
                    turns.Add((role, content));
                }
                else
                {
                    var last = turns[^1];
                    if (last.Role == role)
                    {
                        turns[^1] = (role, last.Text + "\n" + content);
                    }
                    else
                    {
                        turns.Add((role, content));
                    }
                }
            }
        }

        string trimmedUserMsg = userMessage.Trim();
        if (turns.Count == 0 || turns[^1].Role != "user" || turns[^1].Text != trimmedUserMsg)
        {
            if (turns.Count > 0 && turns[^1].Role == "user")
            {
                turns[^1] = ("user", trimmedUserMsg);
            }
            else
            {
                turns.Add(("user", trimmedUserMsg));
            }
        }

        var payload = new Dictionary<string, object>();

        if (!string.IsNullOrWhiteSpace(systemPrompt))
        {
            payload["system_instruction"] = new
            {
                parts = new[] { new { text = systemPrompt } }
            };
        }

        payload["contents"] = turns.Select(t => new
        {
            role = t.Role,
            parts = new[] { new { text = t.Text } }
        }).ToArray();

        payload["generationConfig"] = new
        {
            temperature = Math.Clamp(temperature, 0.0, 2.0),
            maxOutputTokens = Math.Clamp(maxOutputTokens, 32, 2048)
        };

        return JsonSerializer.Serialize(payload);
    }

    private static (string Reply, string? FinishReason) ExtractReply(string responseJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(responseJson);
            if (doc.RootElement.TryGetProperty("candidates", out var candidates) &&
                candidates.ValueKind == JsonValueKind.Array &&
                candidates.GetArrayLength() > 0)
            {
                var first = candidates[0];
                string? finishReason = first.TryGetProperty("finishReason", out var finishEl) &&
                                       finishEl.ValueKind == JsonValueKind.String
                    ? finishEl.GetString()
                    : null;

                if (first.TryGetProperty("content", out var content) &&
                    content.TryGetProperty("parts", out var parts) &&
                    parts.ValueKind == JsonValueKind.Array &&
                    parts.GetArrayLength() > 0)
                {
                    var sb = new StringBuilder();
                    foreach (var part in parts.EnumerateArray())
                    {
                        // Skip internal reasoning parts returned by thinking-capable Gemini models.
                        if (part.TryGetProperty("thought", out var thoughtEl) &&
                            thoughtEl.ValueKind == JsonValueKind.True)
                        {
                            continue;
                        }

                        if (part.TryGetProperty("text", out var textEl) &&
                            textEl.ValueKind == JsonValueKind.String)
                        {
                            sb.Append(textEl.GetString());
                        }
                    }

                    return (sb.ToString().Trim(), finishReason);
                }

                return (string.Empty, finishReason);
            }
        }
        catch
        {
            // Ignore malformed response and fall back to empty string
        }

        return (string.Empty, null);
    }
}
