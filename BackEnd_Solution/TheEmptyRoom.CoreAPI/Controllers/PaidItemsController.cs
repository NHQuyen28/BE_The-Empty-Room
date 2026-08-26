using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.Infrastructure.Interfaces;

namespace TheEmptyRoom.CoreAPI.Controllers;

[ApiController]
[Route("api/paid-items")]
[Authorize]
public class PaidItemsController : ControllerBase
{
    private readonly IPaidItemRepository _paidItemRepository;
    private readonly IUserPaidItemRepository _userPaidItemRepository;

    public PaidItemsController(
        IPaidItemRepository paidItemRepository,
        IUserPaidItemRepository userPaidItemRepository)
    {
        _paidItemRepository = paidItemRepository;
        _userPaidItemRepository = userPaidItemRepository;
    }

    [HttpGet]
    public async Task<IActionResult> GetActiveItems()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
            return Unauthorized(ApiResponse<object>.Fail("User identity is missing."));

        var ownedIds = await _userPaidItemRepository.GetOwnedItemIdsAsync(userId);
        var items = await _paidItemRepository.GetActiveAsync();
        var response = items.Select(item => new PaidItemResponse
        {
            Id = item.Id ?? string.Empty,
            ItemKey = item.ItemKey,
            Name = item.Name,
            Price = item.Price,
            ImageKey = item.ImageKey,
            Owned = item.Id != null && ownedIds.Contains(item.Id)
        }).ToList();

        return Ok(ApiResponse<List<PaidItemResponse>>.Ok(response, "Paid items retrieved."));
    }
}