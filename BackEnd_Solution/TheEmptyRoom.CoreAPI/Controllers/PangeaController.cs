using Microsoft.AspNetCore.Mvc;
using TheEmptyRoom.CoreAPI.DTOs.Requests;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.Infrastructure.Interfaces;

namespace TheEmptyRoom.CoreAPI.Controllers;

[ApiController]
[Route("api/[controller]")]
public class PangeaController : ControllerBase
{
    private readonly IPangeaAiService _pangeaAiService;

    public PangeaController(IPangeaAiService pangeaAiService)
    {
        _pangeaAiService = pangeaAiService;
    }

    /// <summary>
    /// Proxies Pangea AI chat / quiz generation requests to Gemini using the server-side API key.
    /// </summary>
    [HttpPost("chat")]
    [ProducesResponseType(typeof(ApiResponse<PangeaChatResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Chat([FromBody] PangeaChatRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.UserMessage))
        {
            return BadRequest(ApiResponse<object>.Fail("UserMessage is required."));
        }

        try
        {
            var history = request.History?
                .Select(h => (h.Role, h.Content))
                .ToList();

            var (reply, modelUsed) = await _pangeaAiService.GenerateReplyAsync(
                request.UserMessage,
                request.SystemPrompt,
                request.ModelName,
                history,
                request.Temperature,
                request.MaxOutputTokens,
                cancellationToken);

            return Ok(ApiResponse<PangeaChatResponse>.Ok(
                new PangeaChatResponse { Reply = reply, ModelUsed = modelUsed },
                "Pangea response generated."));
        }
        catch (InvalidOperationException ex)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, ApiResponse<object>.Fail(ex.Message));
        }
        catch (Exception ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, ApiResponse<object>.Fail($"AI service error: {ex.Message}"));
        }
    }
}
