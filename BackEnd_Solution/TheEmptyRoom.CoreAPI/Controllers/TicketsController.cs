using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TheEmptyRoom.CoreAPI.DTOs.Requests;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.Infrastructure.Exceptions;
using TheEmptyRoom.Infrastructure.Interfaces;

namespace TheEmptyRoom.CoreAPI.Controllers;

[ApiController]
[Authorize]
[Route("api/tickets")]
public class TicketsController : ControllerBase
{
    private readonly IRewardTicketService _ticketService;
    private readonly ILogger<TicketsController> _logger;

    public TicketsController(
        IRewardTicketService ticketService,
        ILogger<TicketsController> logger)
    {
        _ticketService = ticketService;
        _logger = logger;
    }

    [HttpPost("claim")]
    [EnableRateLimiting("ticket-limiter")]
    [ProducesResponseType(typeof(ApiResponse<ClaimTicketResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> ClaimTicket()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var username = User.FindFirstValue(ClaimTypes.Name) ?? string.Empty;
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Unauthorized(ApiResponse<object>.Fail("User identity is missing.", traceId: HttpContext.TraceIdentifier));
        }

        try
        {
            var result = await _ticketService.ClaimTicketAsync(userId, username);
            var response = new ClaimTicketResponse
            {
                Status = result.Status,
                Code = result.Code
            };

            var message = result.Status switch
            {
                "CLAIMED" => "Nhận mã quà tặng thành công.",
                "HAS_UNUSED_KEY" => "Bạn đang có một mã quà tặng chưa sử dụng.",
                _ => "Hiện đã hết mã quà tặng trong kho."
            };

            return Ok(ApiResponse<ClaimTicketResponse>.Ok(response, message));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error in ClaimTicket for user {UserId}. TraceId={TraceId}", userId, HttpContext.TraceIdentifier);
            return StatusCode(
                StatusCodes.Status500InternalServerError,
                ApiResponse<object>.Fail(
                    "Đã xảy ra lỗi khi nhận mã quà tặng. Vui lòng thử lại sau.",
                    errorCode: AuthErrorCodes.InternalServerError,
                    traceId: HttpContext.TraceIdentifier));
        }
    }

    [HttpGet("my-key")]
    [ProducesResponseType(typeof(ApiResponse<MyTicketKeyResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetMyKey()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Unauthorized(ApiResponse<object>.Fail("User identity is missing.", traceId: HttpContext.TraceIdentifier));
        }

        var result = await _ticketService.GetMyKeyAsync(userId);
        var response = new MyTicketKeyResponse
        {
            HasKey = result.HasKey,
            Status = result.Status,
            Code = result.Code,
            ClaimedAt = result.ClaimedAt,
            TargetItemKey = result.TargetItemKey
        };

        return Ok(ApiResponse<MyTicketKeyResponse>.Ok(response, "Ticket status retrieved."));
    }

    [HttpPost("redeem")]
    [EnableRateLimiting("ticket-limiter")]
    [ProducesResponseType(typeof(ApiResponse<RedeemTicketResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> RedeemTicket([FromBody] RedeemTicketRequest request)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var username = User.FindFirstValue(ClaimTypes.Name) ?? string.Empty;
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Unauthorized(ApiResponse<object>.Fail("User identity is missing.", traceId: HttpContext.TraceIdentifier));
        }

        try
        {
            var result = await _ticketService.RedeemTicketAsync(userId, username, request.Code, request.ItemKey);
            var response = new RedeemTicketResponse
            {
                Code = result.Code,
                ItemKey = result.ItemKey,
                RedeemedAt = result.RedeemedAt,
                OwnedItemKeys = result.OwnedItemKeys
            };

            return Ok(ApiResponse<RedeemTicketResponse>.Ok(response, "Đổi trang phục thành công!"));
        }
        catch (RewardTicketException ex)
        {
            return StatusCode(
                ex.StatusCode,
                ApiResponse<object>.Fail(ex.Message, errorCode: ex.ErrorCode, traceId: HttpContext.TraceIdentifier));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error in RedeemTicket for user {UserId}. TraceId={TraceId}", userId, HttpContext.TraceIdentifier);
            return StatusCode(
                StatusCodes.Status500InternalServerError,
                ApiResponse<object>.Fail(
                    "Đã xảy ra lỗi khi đổi mã quà tặng. Vui lòng thử lại sau.",
                    errorCode: AuthErrorCodes.InternalServerError,
                    traceId: HttpContext.TraceIdentifier));
        }
    }
}

