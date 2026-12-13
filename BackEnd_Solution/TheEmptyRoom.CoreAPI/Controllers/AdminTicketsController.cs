using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TheEmptyRoom.CoreAPI.DTOs.Requests;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.Infrastructure.Exceptions;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.CoreAPI.Controllers;

[ApiController]
[Authorize(Roles = "admin,ADMIN")]
[Route("api/admin/tickets")]
public class AdminTicketsController : ControllerBase
{
    private readonly IRewardTicketService _ticketService;
    private readonly ILogger<AdminTicketsController> _logger;

    public AdminTicketsController(
        IRewardTicketService ticketService,
        ILogger<AdminTicketsController> logger)
    {
        _ticketService = ticketService;
        _logger = logger;
    }

    [HttpPost("generate")]
    [ProducesResponseType(typeof(ApiResponse<GenerateTicketsResponse>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> GenerateTickets([FromBody] GenerateTicketsRequest request)
    {
        var adminId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
        var adminUsername = User.FindFirstValue(ClaimTypes.Name) ?? "admin";

        try
        {
            var result = await _ticketService.GenerateTicketsAsync(
                adminId,
                adminUsername,
                request.Quantity,
                request.TargetItemKey,
                request.Note);

            var response = new GenerateTicketsResponse
            {
                Quantity = result.Quantity,
                BatchId = result.BatchId,
                TargetItemKey = result.TargetItemKey,
                Note = result.Note,
                Codes = result.Codes
            };

            return StatusCode(
                StatusCodes.Status201Created,
                ApiResponse<GenerateTicketsResponse>.Ok(response, $"Đã tạo thành công {result.Quantity} mã quà tặng."));
        }
        catch (RewardTicketException ex)
        {
            return StatusCode(
                ex.StatusCode,
                ApiResponse<object>.Fail(ex.Message, errorCode: ex.ErrorCode, traceId: HttpContext.TraceIdentifier));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error generating tickets by admin {AdminId}. TraceId={TraceId}", adminId, HttpContext.TraceIdentifier);
            return StatusCode(
                StatusCodes.Status500InternalServerError,
                ApiResponse<object>.Fail(
                    "Đã xảy ra lỗi khi tạo mã quà tặng.",
                    errorCode: AuthErrorCodes.InternalServerError,
                    traceId: HttpContext.TraceIdentifier));
        }
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<AdminTicketsListResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetTickets(
        [FromQuery] string? status = "all",
        [FromQuery] string? search = null,
        [FromQuery] int page = 1,
        [FromQuery] int limit = 20)
    {
        var result = await _ticketService.GetAdminTicketsAsync(status, search, page, limit);
        var totalPages = result.Limit > 0 ? (int)Math.Ceiling((double)result.TotalItems / result.Limit) : 0;

        var response = new AdminTicketsListResponse
        {
            Items = result.Items.Select(MapToAdminTicketItem).ToList(),
            Page = result.Page,
            Limit = result.Limit,
            TotalItems = result.TotalItems,
            TotalPages = totalPages,
            Summary = new AdminTicketSummaryResponse
            {
                Available = result.Summary.Available,
                Claimed = result.Summary.Claimed,
                Redeemed = result.Summary.Redeemed,
                Revoked = result.Summary.Revoked,
                Total = result.Summary.Total
            }
        };

        return Ok(ApiResponse<AdminTicketsListResponse>.Ok(response, "Tickets retrieved successfully."));
    }

    [HttpPatch("{id}/revoke")]
    [ProducesResponseType(typeof(ApiResponse<AdminTicketItemResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RevokeTicket(string id)
    {
        var adminId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
        var adminUsername = User.FindFirstValue(ClaimTypes.Name) ?? "admin";

        try
        {
            var revoked = await _ticketService.RevokeTicketAsync(adminId, adminUsername, id);
            return Ok(ApiResponse<AdminTicketItemResponse>.Ok(
                MapToAdminTicketItem(revoked),
                $"Đã thu hồi mã quà tặng '{revoked.Code}'."));
        }
        catch (RewardTicketException ex)
        {
            return StatusCode(
                ex.StatusCode,
                ApiResponse<object>.Fail(ex.Message, errorCode: ex.ErrorCode, traceId: HttpContext.TraceIdentifier));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error revoking ticket {TicketId} by admin {AdminId}. TraceId={TraceId}", id, adminId, HttpContext.TraceIdentifier);
            return StatusCode(
                StatusCodes.Status500InternalServerError,
                ApiResponse<object>.Fail(
                    "Đã xảy ra lỗi khi thu hồi mã quà tặng.",
                    errorCode: AuthErrorCodes.InternalServerError,
                    traceId: HttpContext.TraceIdentifier));
        }
    }

    private static AdminTicketItemResponse MapToAdminTicketItem(RewardTicket ticket) => new()
    {
        Id = ticket.Id ?? string.Empty,
        Code = ticket.Code,
        Status = ticket.Status,
        TargetItemKey = ticket.TargetItemKey,
        BatchId = ticket.BatchId,
        Note = ticket.Note,
        CreatedByAdminId = ticket.CreatedByAdminId,
        CreatedAt = ticket.CreatedAt,
        ClaimedByUserId = ticket.ClaimedByUserId,
        ClaimedByUsername = ticket.ClaimedByUsername,
        ClaimedAt = ticket.ClaimedAt,
        RedeemedByUserId = ticket.RedeemedByUserId,
        RedeemedByUsername = ticket.RedeemedByUsername,
        RedeemedAt = ticket.RedeemedAt,
        RedeemedItemKey = ticket.RedeemedItemKey
    };
}

