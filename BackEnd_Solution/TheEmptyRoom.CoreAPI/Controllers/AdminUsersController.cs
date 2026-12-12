using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using TheEmptyRoom.CoreAPI.DTOs.Requests;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.CoreAPI.Controllers;

[ApiController]
[Authorize(Roles = "admin,ADMIN")]
[Route("api/admin/users")]
public class AdminUsersController : ControllerBase
{
    private readonly IUserRepository _userRepository;
    private readonly IPaymentRepository _paymentRepository;
    private readonly IAdminAuditLogRepository? _auditLogRepository;

    public AdminUsersController(
        IUserRepository userRepository,
        IPaymentRepository paymentRepository,
        IAdminAuditLogRepository? auditLogRepository = null)
    {
        _userRepository = userRepository;
        _paymentRepository = paymentRepository;
        _auditLogRepository = auditLogRepository;
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<PagedResponse<UserResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetUsers(
        [FromQuery] int page = 1,
        [FromQuery] int limit = 10,
        [FromQuery] string? status = null,
        [FromQuery] string? search = null)
    {
        if (page < 1) page = 1;
        if (limit < 1 || limit > 100) limit = 10;

        var (users, totalCount) = await _userRepository.GetUsersAsync(page, limit, search, status);

        var userResponses = users.Select(MapToUserResponse).ToList();
        var pagedResponse = PagedResponse<UserResponse>.Create(userResponses, page, limit, totalCount);

        return Ok(ApiResponse<PagedResponse<UserResponse>>.Ok(pagedResponse, "Users retrieved successfully."));
    }

    [HttpGet("{id}")]
    [ProducesResponseType(typeof(ApiResponse<AdminUserDetailsResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetUserById(string id)
    {
        User? user = null;

        if (string.Equals(id, "me", StringComparison.OrdinalIgnoreCase))
        {
            var currentUserId = User?.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!string.IsNullOrEmpty(currentUserId))
            {
                user = await _userRepository.GetByIdAsync(currentUserId);
            }
        }
        else if (ObjectId.TryParse(id, out _))
        {
            user = await _userRepository.GetByIdAsync(id);
        }

        if (user == null)
        {
            return NotFound(ApiResponse<object>.Fail($"User với ID '{id}' không tồn tại."));
        }

        // Pending payment expiry is handled asynchronously by PaymentExpiryBackgroundService (no write side-effect on GET).
        var payments = await _paymentRepository.GetByUserIdAsync(user.Id!);
        var orderResponses = payments.Select(p => new PaymentResponse
        {
            Id = p.Id ?? string.Empty,
            UserId = p.UserId,
            Username = p.Username,
            UserEmail = p.UserEmail,
            ItemKey = p.ItemKey,
            ItemName = p.ItemName,
            OrderCode = p.OrderCode,
            Amount = p.Amount,
            PaymentGateway = p.PaymentGateway,
            Description = p.Description,
            CheckoutUrl = p.CheckoutUrl,
            Status = p.Status,
            TransactionRef = p.TransactionRef,
            CreatedAt = p.CreatedAt,
            ExpiryTime = p.ExpiryTime ?? p.GetEffectiveExpiryTime(),
            PaidAt = p.PaidAt,
            Note = p.Note
        }).ToList();

        var detailsResponse = new AdminUserDetailsResponse
        {
            User = MapToUserResponse(user),
            Orders = orderResponses
        };

        return Ok(ApiResponse<AdminUserDetailsResponse>.Ok(detailsResponse, "User details retrieved successfully."));
    }

    [HttpPut("{id}")]
    [ProducesResponseType(typeof(ApiResponse<UserResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateUser(string id, [FromBody] AdminUpdateUserRequest request)
    {
        var user = await _userRepository.GetByIdAsync(id);
        if (user == null)
        {
            return NotFound(ApiResponse<object>.Fail($"User với ID '{id}' không tồn tại."));
        }

        var normalizedNewRole = request.Role?.Trim().ToLowerInvariant();
        var normalizedNewStatus = request.Status?.Trim().ToUpperInvariant();

        var isRoleDemoted = string.Equals(user.Role, "admin", StringComparison.OrdinalIgnoreCase)
            && string.Equals(normalizedNewRole, "user", StringComparison.Ordinal);
        var isBecomingBanned = string.Equals(normalizedNewStatus, "BANNED", StringComparison.Ordinal);
        var shouldRevokeSessions = isRoleDemoted || isBecomingBanned;

        var updatedUser = await _userRepository.AdminUpdateUserFieldsAsync(
            user.Id!,
            request.Role,
            request.Status,
            request.DisplayName,
            request.Bio,
            revokeSessions: shouldRevokeSessions) ?? user;

        await WriteAuditLogAsync(new AdminAuditLog
        {
            AdminId = User?.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system",
            AdminUsername = User?.FindFirstValue(ClaimTypes.Name),
            Action = AdminAuditActions.UpdateUser,
            TargetUserId = user.Id!,
            TargetUsername = user.Username,
            Details = $"Role: {user.Role}->{updatedUser.Role}, Status: {user.Status}->{updatedUser.Status}, RevokedSessions: {shouldRevokeSessions}",
            CreatedAt = DateTime.UtcNow
        });

        return Ok(ApiResponse<UserResponse>.Ok(MapToUserResponse(updatedUser), "User updated successfully."));
    }

    [HttpPost("{id}/ban")]
    [ProducesResponseType(typeof(ApiResponse<UserResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> BanUser(string id, [FromBody] BanUserRequest request)
    {
        var user = await _userRepository.GetByIdAsync(id);
        if (user == null)
        {
            return NotFound(ApiResponse<object>.Fail($"User với ID '{id}' không tồn tại."));
        }

        var currentAdminId = User?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!string.IsNullOrWhiteSpace(currentAdminId) &&
            string.Equals(user.Id, currentAdminId, StringComparison.Ordinal))
        {
            return BadRequest(ApiResponse<object>.Fail(
                "Quản trị viên không thể tự khóa tài khoản của chính mình.",
                errorCode: AuthErrorCodes.AdminCannotBanSelf));
        }

        if (string.Equals(user.Role, "admin", StringComparison.OrdinalIgnoreCase))
        {
            return StatusCode(StatusCodes.Status403Forbidden, ApiResponse<object>.Fail(
                "Không thể khóa tài khoản quản trị viên khác.",
                errorCode: AuthErrorCodes.AdminCannotBanAdmin));
        }

        var bannedAt = DateTime.UtcNow;
        DateTime? bannedUntil = null;
        string durationText;

        switch (request.Duration.ToLowerInvariant())
        {
            case "1d":
                bannedUntil = bannedAt.AddDays(1);
                durationText = "1 Ngày";
                break;
            case "3d":
                bannedUntil = bannedAt.AddDays(3);
                durationText = "3 Ngày";
                break;
            case "7d":
                bannedUntil = bannedAt.AddDays(7);
                durationText = "7 Ngày";
                break;
            case "30d":
                bannedUntil = bannedAt.AddDays(30);
                durationText = "30 Ngày";
                break;
            case "permanent":
                bannedUntil = null;
                durationText = "Vĩnh viễn";
                break;
            default:
                bannedUntil = bannedAt.AddDays(7);
                durationText = "7 Ngày";
                break;
        }

        var banInfo = new UserBanInfo
        {
            Reason = request.Reason,
            Duration = request.Duration.ToLowerInvariant(),
            DurationText = durationText,
            BannedAt = bannedAt,
            BannedUntil = bannedUntil,
            Note = request.Note
        };

        var bannedUser = await _userRepository.BanUserAndRevokeSessionsAsync(user.Id!, banInfo) ?? user;

        await WriteAuditLogAsync(new AdminAuditLog
        {
            AdminId = currentAdminId ?? "system",
            AdminUsername = User?.FindFirstValue(ClaimTypes.Name),
            Action = AdminAuditActions.BanUser,
            TargetUserId = user.Id!,
            TargetUsername = user.Username,
            Reason = banInfo.Reason,
            Duration = banInfo.Duration,
            BannedUntil = banInfo.BannedUntil,
            Details = banInfo.Note,
            CreatedAt = bannedAt
        });

        return Ok(ApiResponse<UserResponse>.Ok(MapToUserResponse(bannedUser), $"Đã khóa tài khoản người dùng '{bannedUser.Username}'."));
    }

    [HttpPost("{id}/unban")]
    [ProducesResponseType(typeof(ApiResponse<UserResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UnbanUser(string id)
    {
        var user = await _userRepository.GetByIdAsync(id);
        if (user == null)
        {
            return NotFound(ApiResponse<object>.Fail($"User với ID '{id}' không tồn tại."));
        }

        var unbannedUser = await _userRepository.UnbanUserAsync(user.Id!) ?? user;

        await WriteAuditLogAsync(new AdminAuditLog
        {
            AdminId = User?.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system",
            AdminUsername = User?.FindFirstValue(ClaimTypes.Name),
            Action = AdminAuditActions.UnbanUser,
            TargetUserId = user.Id!,
            TargetUsername = user.Username,
            CreatedAt = DateTime.UtcNow
        });

        return Ok(ApiResponse<UserResponse>.Ok(MapToUserResponse(unbannedUser), $"Đã mở khóa tài khoản người dùng '{unbannedUser.Username}'."));
    }

    private async Task WriteAuditLogAsync(AdminAuditLog log)
    {
        if (_auditLogRepository != null)
        {
            await _auditLogRepository.CreateAsync(log);
        }
    }

    private static UserResponse MapToUserResponse(User user)
    {
        return new UserResponse
        {
            Id = user.Id ?? string.Empty,
            Username = user.Username,
            DisplayName = user.DisplayName ?? user.Username,
            Email = user.Email,
            Bio = user.Bio,
            Role = user.Role,
            Status = user.Status,
            IsWebOnline = user.IsWebOnline,
            IsGameOnline = user.IsGameOnline,
            OwnedItemKeys = user.OwnedItemKeys ?? new List<string>(),
            TotalSpent = user.TotalSpent,
            OrderCount = user.OrderCount,
            CreatedAt = user.CreatedAt,
            LastLogin = user.LastLogin,
            BanInfo = user.BanInfo
        };
    }
}
