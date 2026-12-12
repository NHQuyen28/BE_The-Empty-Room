using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using TheEmptyRoom.CoreAPI.DTOs.Requests;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.Infrastructure.Interfaces;

namespace TheEmptyRoom.CoreAPI.Controllers;

[ApiController]
[Authorize]
[Route("api/[controller]")]
public class UsersController : ControllerBase
{
    private readonly IUserRepository _userRepository;
    private readonly IUserProfileService _userProfileService;

    public UsersController(IUserRepository userRepository, IUserProfileService userProfileService)
    {
        _userRepository = userRepository;
        _userProfileService = userProfileService;
    }

    /// <summary>
    /// Get current logged-in user profile.
    /// </summary>
    [HttpGet("me")]
    [HttpGet("/api/user/profile")]
    [ProducesResponseType(typeof(ApiResponse<UserResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetCurrentUser()
    {
        var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(currentUserId))
        {
            return Unauthorized(ApiResponse<object>.Fail("User identity is missing."));
        }

        var user = await _userProfileService.GetProfileAsync(currentUserId);
        if (user == null)
        {
            return NotFound(ApiResponse<object>.Fail("User not found."));
        }

        var response = new UserResponse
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

        return Ok(ApiResponse<UserResponse>.Ok(response, "Current user profile retrieved successfully."));
    }

    /// <summary>
    /// Update current user's profile (displayName, bio).
    /// </summary>
    [HttpPut("profile")]
    [HttpPut("/api/user/profile")]
    [ProducesResponseType(typeof(ApiResponse<UserResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> UpdateProfile([FromBody] UpdateProfileRequest request)
    {
        if (!ModelState.IsValid)
        {
            var validationErrors = ModelState.Values
                .SelectMany(v => v.Errors)
                .Select(e => e.ErrorMessage)
                .ToList();
            return BadRequest(ApiResponse<object>.Fail("Validation failed.", validationErrors));
        }

        var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(currentUserId))
        {
            return Unauthorized(ApiResponse<object>.Fail("User identity is missing."));
        }

        try
        {
            var updatedUser = await _userProfileService.UpdateProfileAsync(currentUserId, request.DisplayName, request.Bio);
            var response = new UserResponse
            {
                Id = updatedUser.Id ?? string.Empty,
                Username = updatedUser.Username,
                DisplayName = updatedUser.DisplayName ?? updatedUser.Username,
                Email = updatedUser.Email,
                Bio = updatedUser.Bio,
                Role = updatedUser.Role,
                Status = updatedUser.Status,
                IsWebOnline = updatedUser.IsWebOnline,
                IsGameOnline = updatedUser.IsGameOnline,
                OwnedItemKeys = updatedUser.OwnedItemKeys ?? new List<string>(),
                TotalSpent = updatedUser.TotalSpent,
                OrderCount = updatedUser.OrderCount,
                CreatedAt = updatedUser.CreatedAt,
                LastLogin = updatedUser.LastLogin,
                BanInfo = updatedUser.BanInfo
            };

            return Ok(ApiResponse<UserResponse>.Ok(response, "Profile updated successfully."));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiResponse<object>.Fail(ex.Message));
        }
    }

    /// <summary>
    /// Change password for currently logged-in user.
    /// </summary>
    [HttpPut("change-password")]
    [HttpPut("/api/user/change-password")]
    [ProducesResponseType(typeof(ApiResponse<string>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request)
    {
        if (!ModelState.IsValid)
        {
            var validationErrors = ModelState.Values
                .SelectMany(v => v.Errors)
                .Select(e => e.ErrorMessage)
                .ToList();
            return BadRequest(ApiResponse<object>.Fail("Validation failed.", validationErrors));
        }

        var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(currentUserId))
        {
            return Unauthorized(ApiResponse<object>.Fail("User identity is missing."));
        }

        try
        {
            await _userProfileService.ChangePasswordAsync(currentUserId, request.CurrentPassword, request.NewPassword);
            return Ok(ApiResponse<string?>.Ok(null, "Password changed successfully."));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiResponse<object>.Fail(ex.Message));
        }
    }

    /// <summary>
    /// Get users with pagination (Admin only).
    /// </summary>
    [HttpGet]
    [Authorize(Roles = "admin,ADMIN")]
    [ProducesResponseType(typeof(ApiResponse<List<UserResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAllUsers([FromQuery] int page = 1, [FromQuery] int pageSize = 20)
    {
        if (page < 1) page = 1;
        if (pageSize < 1) pageSize = 20;
        if (pageSize > 100) pageSize = 100;

        var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var users = await _userRepository.GetAllAsync(page, pageSize);

        var response = users.Select(u => new UserResponse
        {
            Id = u.Id ?? string.Empty,
            Username = u.Username,
            DisplayName = u.DisplayName ?? u.Username,
            Email = u.Id == currentUserId ? u.Email : string.Empty,
            Role = u.Role,
            Status = u.Status,
            IsWebOnline = u.IsWebOnline,
            IsGameOnline = u.IsGameOnline,
            CreatedAt = u.CreatedAt,
            LastLogin = u.LastLogin
        }).ToList();

        return Ok(ApiResponse<List<UserResponse>>.Ok(response, "Users retrieved successfully."));
    }

    /// <summary>
    /// Get user by ID. Returns full UserResponse only for self or Admin; otherwise returns minimal PublicUserResponse.
    /// </summary>
    [HttpGet("{id}")]
    [ProducesResponseType(typeof(ApiResponse<UserResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<PublicUserResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetUserById(string id)
    {
        if (!ObjectId.TryParse(id, out _))
        {
            return NotFound(ApiResponse<object>.Fail("User not found."));
        }

        var user = await _userRepository.GetByIdAsync(id);
        if (user == null)
        {
            return NotFound(ApiResponse<object>.Fail("User not found."));
        }

        var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var isSelf = string.Equals(user.Id, currentUserId, StringComparison.Ordinal);
        var isAdmin = User.IsInRole("admin") || User.IsInRole("ADMIN");

        if (!isSelf && !isAdmin)
        {
            var publicProfile = new PublicUserResponse
            {
                Id = user.Id ?? string.Empty,
                Username = user.Username,
                DisplayName = user.DisplayName ?? user.Username
            };
            return Ok(ApiResponse<PublicUserResponse>.Ok(publicProfile, "User retrieved successfully."));
        }

        var response = new UserResponse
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

        return Ok(ApiResponse<UserResponse>.Ok(response, "User retrieved successfully."));
    }
}
