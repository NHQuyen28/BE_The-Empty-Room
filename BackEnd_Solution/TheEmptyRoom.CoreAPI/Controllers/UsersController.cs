using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.Infrastructure.Interfaces;

namespace TheEmptyRoom.CoreAPI.Controllers;

[ApiController]
[Authorize]
[Route("api/[controller]")]
public class UsersController : ControllerBase
{
    private readonly IUserRepository _userRepository;

    public UsersController(IUserRepository userRepository)
    {
        _userRepository = userRepository;
    }

    /// <summary>
    /// Get current logged-in user profile.
    /// </summary>
    [HttpGet("me")]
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

        var user = await _userRepository.GetByIdAsync(currentUserId);
        if (user == null)
        {
            return NotFound(ApiResponse<object>.Fail("User not found."));
        }

        var response = new UserResponse
        {
            Id = user.Id ?? string.Empty,
            Username = user.Username,
            Email = user.Email,
            CreatedAt = user.CreatedAt
        };

        return Ok(ApiResponse<UserResponse>.Ok(response, "Current user profile retrieved successfully."));
    }

    /// <summary>
    /// Get users with pagination.
    /// </summary>
    [HttpGet]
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
            Email = u.Id == currentUserId ? u.Email : string.Empty,
            CreatedAt = u.CreatedAt
        }).ToList();

        return Ok(ApiResponse<List<UserResponse>>.Ok(response, "Users retrieved successfully."));
    }

    /// <summary>
    /// Get user by ID.
    /// </summary>
    [HttpGet("{id}")]
    [ProducesResponseType(typeof(ApiResponse<UserResponse>), StatusCodes.Status200OK)]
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
        var response = new UserResponse
        {
            Id = user.Id ?? string.Empty,
            Username = user.Username,
            Email = user.Id == currentUserId ? user.Email : string.Empty,
            CreatedAt = user.CreatedAt
        };

        return Ok(ApiResponse<UserResponse>.Ok(response, "User retrieved successfully."));
    }
}
