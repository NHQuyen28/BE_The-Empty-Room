using Microsoft.AspNetCore.Mvc;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.Infrastructure.Interfaces;

namespace TheEmptyRoom.CoreAPI.Controllers;

[ApiController]
[Route("api/[controller]")]
public class UsersController : ControllerBase
{
    private readonly IUserRepository _userRepository;

    public UsersController(IUserRepository userRepository)
    {
        _userRepository = userRepository;
    }

    /// <summary>
    /// Get all users (public endpoint, no auth required).
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<List<UserResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAllUsers()
    {
        var users = await _userRepository.GetAllAsync();

        var response = users.Select(u => new UserResponse
        {
            Id = u.Id ?? string.Empty,
            Username = u.Username,
            Email = u.Email,
            CreatedAt = u.CreatedAt
        }).ToList();

        return Ok(ApiResponse<List<UserResponse>>.Ok(response, "Users retrieved successfully."));
    }

    /// <summary>
    /// Get user by ID (public endpoint).
    /// </summary>
    [HttpGet("{id}")]
    [ProducesResponseType(typeof(ApiResponse<UserResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetUserById(string id)
    {
        var user = await _userRepository.GetByIdAsync(id);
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

        return Ok(ApiResponse<UserResponse>.Ok(response, "User retrieved successfully."));
    }
}
