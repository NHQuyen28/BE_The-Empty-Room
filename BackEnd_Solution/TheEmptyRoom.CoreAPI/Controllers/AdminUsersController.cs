using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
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

    public AdminUsersController(
        IUserRepository userRepository,
        IPaymentRepository paymentRepository)
    {
        _userRepository = userRepository;
        _paymentRepository = paymentRepository;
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

        var userResponses = users.Select(user => MapToUserResponse(user)).ToList();
        var pagedResponse = PagedResponse<UserResponse>.Create(userResponses, page, limit, totalCount);

        return Ok(ApiResponse<PagedResponse<UserResponse>>.Ok(pagedResponse, "Users retrieved successfully."));
    }

    [HttpGet("{id}")]
    [ProducesResponseType(typeof(ApiResponse<AdminUserDetailsResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetUserById(string id)
    {
        User? user = null;

        // Support "me" or FE mock avatar link "USR-8901"
        if (string.Equals(id, "me", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(id, "USR-8901", StringComparison.OrdinalIgnoreCase))
        {
            var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!string.IsNullOrEmpty(currentUserId))
            {
                user = await _userRepository.GetByIdAsync(currentUserId);
            }
        }

        user ??= await _userRepository.GetByIdAsync(id);
        if (user == null)
        {
            return NotFound(ApiResponse<object>.Fail($"User với ID hoặc Username '{id}' không tồn tại."));
        }

        await _paymentRepository.ExpirePendingPaymentsAsync(DateTime.UtcNow);
        var payments = await _paymentRepository.GetByUserIdAsync(user.Id ?? id);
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

        if (!string.IsNullOrWhiteSpace(request.Role))
        {
            var role = request.Role.Trim().ToLowerInvariant();
            if (role == "admin" || role == "user")
            {
                user.Role = role;
            }
        }

        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            var status = request.Status.Trim().ToUpperInvariant();
            if (status == "ACTIVE" || status == "PENDING" || status == "BANNED")
            {
                user.Status = status;
                if (status != "BANNED")
                {
                    user.BanInfo = null;
                }
            }
        }

        if (request.Bio != null)
        {
            user.Bio = request.Bio;
        }

        if (!string.IsNullOrWhiteSpace(request.DisplayName))
        {
            user.DisplayName = request.DisplayName.Trim();
        }

        await _userRepository.UpdateAsync(user);

        return Ok(ApiResponse<UserResponse>.Ok(MapToUserResponse(user), "User updated successfully."));
    }

    [HttpPost("{id}/ban")]
    [ProducesResponseType(typeof(ApiResponse<UserResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> BanUser(string id, [FromBody] BanUserRequest request)
    {
        var user = await _userRepository.GetByIdAsync(id);
        if (user == null)
        {
            return NotFound(ApiResponse<object>.Fail($"User với ID '{id}' không tồn tại."));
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

        user.Status = "BANNED";
        user.BanInfo = new UserBanInfo
        {
            Reason = request.Reason,
            Duration = request.Duration.ToLowerInvariant(),
            DurationText = durationText,
            BannedAt = bannedAt,
            BannedUntil = bannedUntil,
            Note = request.Note
        };

        await _userRepository.UpdateAsync(user);

        return Ok(ApiResponse<UserResponse>.Ok(MapToUserResponse(user), $"Đã khóa tài khoản người dùng '{user.Username}'."));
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

        user.Status = "ACTIVE";
        user.BanInfo = null;

        await _userRepository.UpdateAsync(user);

        return Ok(ApiResponse<UserResponse>.Ok(MapToUserResponse(user), $"Đã mở khóa tài khoản người dùng '{user.Username}'."));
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
