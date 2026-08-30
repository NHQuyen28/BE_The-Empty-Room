using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using TheEmptyRoom.CoreAPI.DTOs.Requests;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.CoreAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class GameSavesController : ControllerBase
    {
        private readonly IGameSaveService _gameSaveService;

        public GameSavesController(IGameSaveService gameSaveService)
        {
            _gameSaveService = gameSaveService;
        }

        /// <summary>
        /// Get all game saves for the currently logged-in user.
        /// </summary>
        [HttpGet]
        [ProducesResponseType(typeof(ApiResponse<IEnumerable<GameSaveResponse>>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> GetMySaves()
        {
            try
            {
                var userId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("id");

                if (string.IsNullOrEmpty(userId))
                {
                    return Unauthorized(ApiResponse<object>.Fail("User is not authenticated or token is invalid."));
                }

                var saves = await _gameSaveService.GetSavesByHostIdAsync(userId);

                var responseList = saves.Select(save => new GameSaveResponse
                {
                    SaveID = save.SaveID,
                    HostID = save.HostID,
                    SavedLevel = save.SavedLevel,
                    LobbyItems = save.LobbyItems
                }).ToList();

                return Ok(ApiResponse<IEnumerable<GameSaveResponse>>.Ok(responseList, "User saves retrieved successfully."));
            }
            catch (Exception ex)
            {
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponse<object>.Fail(ex.Message));
            }
        }

        /// <summary>
        /// Create a new game save session (Secured by JWT Token).
        /// </summary>
        [HttpPost]
        [ProducesResponseType(typeof(ApiResponse<GameSaveResponse>), StatusCodes.Status201Created)]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> CreateSave([FromBody] GameSaveRequest request)
        {
            if (!ModelState.IsValid)
            {
                var validationErrors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToList();
                return BadRequest(ApiResponse<object>.Fail("Validation failed.", validationErrors));
            }

            try
            {
                var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("id");
                if (string.IsNullOrEmpty(currentUserId))
                {
                    return Unauthorized(ApiResponse<object>.Fail("Token is invalid or expired."));
                }

                var existingSave = await _gameSaveService.GetSaveByIdAsync(request.SaveID);
                if (existingSave != null)
                {
                    return BadRequest(ApiResponse<object>.Fail("SaveID already exists. Use PUT to update."));
                }

                var newSave = new GameSave
                {
                    SaveID = request.SaveID,
                    HostID = currentUserId, 
                    SavedLevel = request.SavedLevel,
                    LobbyItems = request.LobbyItems
                };

                await _gameSaveService.CreateSaveAsync(newSave);

                var response = new GameSaveResponse
                {
                    SaveID = newSave.SaveID,
                    HostID = newSave.HostID,
                    SavedLevel = newSave.SavedLevel,
                    LobbyItems = newSave.LobbyItems
                };

                return StatusCode(StatusCodes.Status201Created, ApiResponse<GameSaveResponse>.Ok(response, "Save game created successfully."));
            }
            catch (Exception ex)
            {
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponse<object>.Fail(ex.Message));
            }
        }

        /// <summary>
        /// Update an existing game save session (Secured by JWT Token).
        /// </summary>
        [HttpPut("{saveId}")]
        [ProducesResponseType(typeof(ApiResponse<GameSaveResponse>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> UpdateSave(string saveId, [FromBody] GameSaveRequest request)
        {
            if (!ModelState.IsValid)
            {
                var validationErrors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToList();
                return BadRequest(ApiResponse<object>.Fail("Validation failed.", validationErrors));
            }

            try
            {
                var existingSave = await _gameSaveService.GetSaveByIdAsync(saveId);
                if (existingSave == null)
                {
                    return NotFound(ApiResponse<object>.Fail("Save game not found."));
                }

                var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("id");

                if (existingSave.HostID != currentUserId)
                {
                    return StatusCode(StatusCodes.Status403Forbidden, ApiResponse<object>.Fail("You do not have permission to update someone else's save file."));
                }

                var updatedSave = new GameSave
                {
                    Id = existingSave.Id,
                    SaveID = saveId,
                    HostID = existingSave.HostID, 
                    SavedLevel = request.SavedLevel,
                    LobbyItems = request.LobbyItems
                };

                var success = await _gameSaveService.UpdateSaveAsync(saveId, updatedSave);
                if (!success)
                {
                    return StatusCode(StatusCodes.Status500InternalServerError, ApiResponse<object>.Fail("Failed to update save game."));
                }

                var response = new GameSaveResponse
                {
                    SaveID = updatedSave.SaveID,
                    HostID = updatedSave.HostID,
                    SavedLevel = updatedSave.SavedLevel,
                    LobbyItems = updatedSave.LobbyItems
                };

                return Ok(ApiResponse<GameSaveResponse>.Ok(response, "Save game updated successfully."));
            }
            catch (Exception ex)
            {
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponse<object>.Fail(ex.Message));
            }
        }

        /// <summary>
        /// Delete a game save session.
        /// </summary>
        [HttpDelete("{saveId}")]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> DeleteSave(string saveId)
        {
            try
            {
                var existingSave = await _gameSaveService.GetSaveByIdAsync(saveId);
                if (existingSave == null)
                {
                    return NotFound(ApiResponse<object>.Fail("Save game not found or already deleted."));
                }

                var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("id");
                if (existingSave.HostID != currentUserId)
                {
                    return StatusCode(StatusCodes.Status403Forbidden, ApiResponse<object>.Fail("You do not have permission to delete this save."));
                }

                var success = await _gameSaveService.DeleteSaveAsync(saveId);
                if (!success)
                {
                    return StatusCode(StatusCodes.Status500InternalServerError, ApiResponse<object>.Fail("Failed to delete save game."));
                }

                return Ok(ApiResponse<object>.Ok(null, "Save game deleted successfully."));
            }
            catch (Exception ex)
            {
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponse<object>.Fail(ex.Message));
            }
        }
    }
}