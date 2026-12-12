using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using TheEmptyRoom.CoreAPI.DTOs.Requests;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Interfaces;

namespace TheEmptyRoom.CoreAPI.Controllers;

[ApiController]
[Authorize]
[EnableRateLimiting("ai-limiter")]
[Route("api/[controller]")]
public class PangeaController : ControllerBase
{
    private const int HardMaxOutputTokens = 512;
    private const int HardMaxUserMessageLength = 1000;

    private readonly IPangeaAiService _pangeaAiService;
    private readonly GeminiSettings _geminiSettings;
    private readonly ILogger<PangeaController>? _logger;

    public PangeaController(
        IPangeaAiService pangeaAiService,
        IOptions<GeminiSettings>? geminiSettings = null,
        ILogger<PangeaController>? logger = null)
    {
        _pangeaAiService = pangeaAiService;
        _geminiSettings = geminiSettings?.Value ?? new GeminiSettings();
        _logger = logger;
    }

    /// <summary>
    /// Authenticated, rate-limited, Server-Authoritative proxy for Pangea AI chat.
    /// Locks SystemPrompt to server preset, restricts ModelName to allowlist, and caps message length & output tokens.
    /// </summary>
    [HttpPost("chat")]
    [ProducesResponseType(typeof(ApiResponse<PangeaChatResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status502BadGateway)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Chat([FromBody] PangeaChatRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.UserMessage))
        {
            return BadRequest(ApiResponse<object>.Fail("UserMessage is required."));
        }

        var maxMsgLen = Math.Clamp(_geminiSettings.MaxUserMessageLength, 1, HardMaxUserMessageLength);
        if (request.UserMessage.Length > maxMsgLen)
        {
            return BadRequest(ApiResponse<object>.Fail($"UserMessage must not exceed {maxMsgLen} characters."));
        }

        // Server-Authoritative: enforce allowlisted model, server-controlled system prompt preset, and hard token cap.
        var allowedModels = (_geminiSettings.AllowedModels ?? new List<string>())
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .Select(m => m.Trim())
            .ToList();
        var defaultModel = !string.IsNullOrWhiteSpace(_geminiSettings.DefaultModel)
            ? _geminiSettings.DefaultModel.Trim()
            : "gemini-flash-lite-latest";

        var resolvedModel = !string.IsNullOrWhiteSpace(request.ModelName) &&
                            allowedModels.Any(m => string.Equals(m, request.ModelName.Trim(), StringComparison.OrdinalIgnoreCase))
            ? allowedModels.First(m => string.Equals(m, request.ModelName.Trim(), StringComparison.OrdinalIgnoreCase))
            : defaultModel;

        var serverSystemPrompt = _geminiSettings.SystemPromptPreset;
        var maxTokensCap = Math.Clamp(_geminiSettings.MaxOutputTokensLimit, 32, HardMaxOutputTokens);
        var cappedOutputTokens = Math.Clamp(request.MaxOutputTokens, 32, maxTokensCap);

        try
        {
            var history = request.History?
                .Select(h => (h.Role, h.Content))
                .ToList();

            var (reply, modelUsed) = await _pangeaAiService.GenerateReplyAsync(
                request.UserMessage,
                serverSystemPrompt,
                resolvedModel,
                history,
                request.Temperature,
                cappedOutputTokens,
                cancellationToken);

            return Ok(ApiResponse<PangeaChatResponse>.Ok(
                new PangeaChatResponse { Reply = reply, ModelUsed = modelUsed },
                "Pangea response generated."));
        }
        catch (InvalidOperationException ex)
        {
            _logger?.LogWarning(ex, "Pangea AI configuration unavailable. TraceId={TraceId}", HttpContext?.TraceIdentifier);
            return StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                ApiResponse<object>.Fail(
                    "Dịch vụ Pangea AI hiện chưa sẵn sàng.",
                    errorCode: AuthErrorCodes.AiServiceError,
                    traceId: HttpContext?.TraceIdentifier));
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Pangea AI upstream call failed. TraceId={TraceId}", HttpContext?.TraceIdentifier);
            return StatusCode(
                StatusCodes.Status502BadGateway,
                ApiResponse<object>.Fail(
                    "Dịch vụ AI đang tạm thời gián đoạn. Vui lòng thử lại sau.",
                    errorCode: AuthErrorCodes.AiServiceError,
                    traceId: HttpContext?.TraceIdentifier));
        }
    }
}
