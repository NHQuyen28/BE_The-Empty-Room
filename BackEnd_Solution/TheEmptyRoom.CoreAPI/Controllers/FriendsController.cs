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
[Route("api/friends")]
public class FriendsController : ControllerBase
{
    private readonly IFriendService _friendService;
    private readonly ILogger<FriendsController> _logger;

    public FriendsController(IFriendService friendService, ILogger<FriendsController> logger)
    {
        _friendService = friendService;
        _logger = logger;
    }

    [HttpGet("search")]
    [ProducesResponseType(typeof(ApiResponse<List<FriendSearchItemResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SearchUsers([FromQuery] string? q = null, [FromQuery] int limit = 10)
    {
        var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(currentUserId))
            return Unauthorized(ApiResponse<object>.Fail("User identity is missing.", traceId: HttpContext.TraceIdentifier));

        var items = await _friendService.SearchUsersAsync(currentUserId, q, limit);
        var response = items.Select(i => new FriendSearchItemResponse
        {
            UserId = i.UserId,
            Username = i.Username,
            DisplayName = i.DisplayName,
            RelationStatus = i.RelationStatus,
            FriendshipId = i.FriendshipId
        }).ToList();

        return Ok(ApiResponse<List<FriendSearchItemResponse>>.Ok(response, "Search completed."));
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<PagedResponse<FriendItemResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetFriends(
        [FromQuery] string? search = null,
        [FromQuery] int page = 1,
        [FromQuery] int limit = 20)
    {
        var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(currentUserId))
            return Unauthorized(ApiResponse<object>.Fail("User identity is missing.", traceId: HttpContext.TraceIdentifier));

        var (items, totalCount, safePage, safeLimit) = await _friendService.GetFriendsAsync(currentUserId, search, page, limit);
        var mapped = items.Select(i => new FriendItemResponse
        {
            FriendshipId = i.FriendshipId,
            UserId = i.UserId,
            Username = i.Username,
            DisplayName = i.DisplayName,
            FriendsSince = i.FriendsSince
        }).ToList();

        var paged = PagedResponse<FriendItemResponse>.Create(mapped, safePage, safeLimit, totalCount);
        return Ok(ApiResponse<PagedResponse<FriendItemResponse>>.Ok(paged, "Friends retrieved."));
    }

    [HttpGet("requests")]
    [ProducesResponseType(typeof(ApiResponse<FriendRequestsResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetFriendRequests()
    {
        var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(currentUserId))
            return Unauthorized(ApiResponse<object>.Fail("User identity is missing.", traceId: HttpContext.TraceIdentifier));

        var summary = await _friendService.GetFriendRequestsAsync(currentUserId);
        var response = new FriendRequestsResponse
        {
            Incoming = summary.Incoming.Select(i => new FriendRequestItemResponse
            {
                FriendshipId = i.FriendshipId,
                UserId = i.UserId,
                Username = i.Username,
                DisplayName = i.DisplayName,
                CreatedAt = i.CreatedAt
            }).ToList(),
            Outgoing = summary.Outgoing.Select(o => new FriendRequestItemResponse
            {
                FriendshipId = o.FriendshipId,
                UserId = o.UserId,
                Username = o.Username,
                DisplayName = o.DisplayName,
                CreatedAt = o.CreatedAt
            }).ToList(),
            IncomingCount = summary.IncomingCount
        };

        return Ok(ApiResponse<FriendRequestsResponse>.Ok(response, "Friend requests retrieved."));
    }

    [HttpPost("requests")]
    [EnableRateLimiting("friends-limiter")]
    [ProducesResponseType(typeof(ApiResponse<SendFriendRequestResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SendFriendRequest([FromBody] SendFriendRequestDto request)
    {
        var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(currentUserId))
            return Unauthorized(ApiResponse<object>.Fail("User identity is missing.", traceId: HttpContext.TraceIdentifier));

        try
        {
            var result = await _friendService.SendFriendRequestAsync(
                currentUserId,
                request.TargetUserId,
                request.TargetUsername);

            var response = new SendFriendRequestResponse
            {
                FriendshipId = result.FriendshipId,
                Status = result.Status,
                AutoAccepted = result.AutoAccepted,
                FriendUserId = result.FriendUserId,
                FriendUsername = result.FriendUsername
            };

            var message = result.AutoAccepted
                ? $"Bạn và '{result.FriendUsername}' đã trở thành bạn bè!"
                : $"Đã gửi lời mời kết bạn tới '{result.FriendUsername}'.";

            return Ok(ApiResponse<SendFriendRequestResponse>.Ok(response, message));
        }
        catch (FriendException ex)
        {
            return StatusCode(
                ex.StatusCode,
                ApiResponse<object>.Fail(ex.Message, errorCode: ex.ErrorCode, traceId: HttpContext.TraceIdentifier));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error in SendFriendRequest for user {UserId}. TraceId={TraceId}", currentUserId, HttpContext.TraceIdentifier);
            return StatusCode(
                StatusCodes.Status500InternalServerError,
                ApiResponse<object>.Fail(
                    "Đã xảy ra lỗi khi gửi lời mời kết bạn.",
                    errorCode: AuthErrorCodes.InternalServerError,
                    traceId: HttpContext.TraceIdentifier));
        }
    }

    [HttpPost("requests/{friendshipId}/accept")]
    [ProducesResponseType(typeof(ApiResponse<FriendItemResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> AcceptFriendRequest(string friendshipId)
    {
        var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(currentUserId))
            return Unauthorized(ApiResponse<object>.Fail("User identity is missing.", traceId: HttpContext.TraceIdentifier));

        try
        {
            var friend = await _friendService.AcceptRequestAsync(currentUserId, friendshipId);
            var response = new FriendItemResponse
            {
                FriendshipId = friend.FriendshipId,
                UserId = friend.UserId,
                Username = friend.Username,
                DisplayName = friend.DisplayName,
                FriendsSince = friend.FriendsSince
            };

            return Ok(ApiResponse<FriendItemResponse>.Ok(response, $"Bạn và '{friend.Username}' đã trở thành bạn bè!"));
        }
        catch (FriendException ex)
        {
            return StatusCode(
                ex.StatusCode,
                ApiResponse<object>.Fail(ex.Message, errorCode: ex.ErrorCode, traceId: HttpContext.TraceIdentifier));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error in AcceptFriendRequest {FriendshipId} for user {UserId}. TraceId={TraceId}", friendshipId, currentUserId, HttpContext.TraceIdentifier);
            return StatusCode(
                StatusCodes.Status500InternalServerError,
                ApiResponse<object>.Fail(
                    "Đã xảy ra lỗi khi chấp nhận lời mời kết bạn.",
                    errorCode: AuthErrorCodes.InternalServerError,
                    traceId: HttpContext.TraceIdentifier));
        }
    }

    [HttpPost("requests/{friendshipId}/reject")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RejectFriendRequest(string friendshipId)
    {
        var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(currentUserId))
            return Unauthorized(ApiResponse<object>.Fail("User identity is missing.", traceId: HttpContext.TraceIdentifier));

        try
        {
            await _friendService.RejectRequestAsync(currentUserId, friendshipId);
            return Ok(ApiResponse<object>.Ok(null, "Đã từ chối lời mời kết bạn."));
        }
        catch (FriendException ex)
        {
            return StatusCode(
                ex.StatusCode,
                ApiResponse<object>.Fail(ex.Message, errorCode: ex.ErrorCode, traceId: HttpContext.TraceIdentifier));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error in RejectFriendRequest {FriendshipId} for user {UserId}. TraceId={TraceId}", friendshipId, currentUserId, HttpContext.TraceIdentifier);
            return StatusCode(
                StatusCodes.Status500InternalServerError,
                ApiResponse<object>.Fail(
                    "Đã xảy ra lỗi khi từ chối lời mời kết bạn.",
                    errorCode: AuthErrorCodes.InternalServerError,
                    traceId: HttpContext.TraceIdentifier));
        }
    }

    [HttpDelete("requests/{friendshipId}")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CancelFriendRequest(string friendshipId)
    {
        var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(currentUserId))
            return Unauthorized(ApiResponse<object>.Fail("User identity is missing.", traceId: HttpContext.TraceIdentifier));

        try
        {
            await _friendService.CancelSentRequestAsync(currentUserId, friendshipId);
            return Ok(ApiResponse<object>.Ok(null, "Đã hủy lời mời kết bạn."));
        }
        catch (FriendException ex)
        {
            return StatusCode(
                ex.StatusCode,
                ApiResponse<object>.Fail(ex.Message, errorCode: ex.ErrorCode, traceId: HttpContext.TraceIdentifier));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error in CancelFriendRequest {FriendshipId} for user {UserId}. TraceId={TraceId}", friendshipId, currentUserId, HttpContext.TraceIdentifier);
            return StatusCode(
                StatusCodes.Status500InternalServerError,
                ApiResponse<object>.Fail(
                    "Đã xảy ra lỗi khi hủy lời mời kết bạn.",
                    errorCode: AuthErrorCodes.InternalServerError,
                    traceId: HttpContext.TraceIdentifier));
        }
    }

    [HttpDelete("{friendUserId}")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Unfriend(string friendUserId)
    {
        var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(currentUserId))
            return Unauthorized(ApiResponse<object>.Fail("User identity is missing.", traceId: HttpContext.TraceIdentifier));

        try
        {
            await _friendService.UnfriendAsync(currentUserId, friendUserId);
            return Ok(ApiResponse<object>.Ok(null, "Đã hủy kết bạn."));
        }
        catch (FriendException ex)
        {
            return StatusCode(
                ex.StatusCode,
                ApiResponse<object>.Fail(ex.Message, errorCode: ex.ErrorCode, traceId: HttpContext.TraceIdentifier));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error in Unfriend {FriendUserId} for user {UserId}. TraceId={TraceId}", friendUserId, currentUserId, HttpContext.TraceIdentifier);
            return StatusCode(
                StatusCodes.Status500InternalServerError,
                ApiResponse<object>.Fail(
                    "Đã xảy ra lỗi khi hủy kết bạn.",
                    errorCode: AuthErrorCodes.InternalServerError,
                    traceId: HttpContext.TraceIdentifier));
        }
    }
}

