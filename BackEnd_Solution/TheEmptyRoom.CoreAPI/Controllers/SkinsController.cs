using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using TheEmptyRoom.CoreAPI.DTOs.Requests;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.CoreAPI.Controllers;

[ApiController]
[Route("api/store/skins")]
[Route("api/skins")]
[Route("api/paid-items")]
public class SkinsController : ControllerBase
{
    public const string ActiveSkinsCacheKey = "ter_active_skins";
    private readonly ISkinRepository _skinRepository;
    private readonly IUserRepository _userRepository;
    private readonly IMemoryCache? _cache;

    public SkinsController(
        ISkinRepository skinRepository,
        IUserRepository userRepository,
        IMemoryCache? cache = null)
    {
        _skinRepository = skinRepository;
        _userRepository = userRepository;
        _cache = cache;
    }

    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> GetActiveSkins()
    {
        List<Skin> skins;
        if (_cache != null)
        {
            skins = await _cache.GetOrCreateAsync(ActiveSkinsCacheKey, async entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5);
                return await _skinRepository.GetActiveAsync();
            }) ?? new List<Skin>();
        }
        else
        {
            skins = await _skinRepository.GetActiveAsync();
        }

        List<string> ownedKeys = new();
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!string.IsNullOrWhiteSpace(userId))
        {
            var user = await _userRepository.GetByIdAsync(userId);
            if (user != null)
            {
                await _userRepository.EnsureUserHasDefaultSkinAsync(user);
                ownedKeys = user.OwnedItemKeys ?? new List<string>();
            }
        }

        var response = skins.Select(skin => MapToSkinResponse(
            skin,
            ownedKeys.Any(k => string.Equals(k, skin.ItemKey, StringComparison.OrdinalIgnoreCase))
        )).ToList();

        return Ok(ApiResponse<List<SkinResponse>>.Ok(response, "Skins retrieved successfully."));
    }

    [HttpGet("{itemKey}")]
    [AllowAnonymous]
    public async Task<IActionResult> GetSkinByKey(string itemKey)
    {
        var skin = await _skinRepository.GetByKeyAsync(itemKey);
        if (skin is null)
            return NotFound(ApiResponse<object>.Fail($"Skin '{itemKey}' not found."));

        var isOwned = false;
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!string.IsNullOrWhiteSpace(userId))
        {
            var user = await _userRepository.GetByIdAsync(userId);
            if (user != null)
            {
                await _userRepository.EnsureUserHasDefaultSkinAsync(user);
                if (user.OwnedItemKeys != null &&
                    user.OwnedItemKeys.Any(k => string.Equals(k, skin.ItemKey, StringComparison.OrdinalIgnoreCase)))
                {
                    isOwned = true;
                }
            }
        }

        var response = MapToSkinResponse(skin, isOwned);

        return Ok(ApiResponse<SkinResponse>.Ok(response, "Skin details retrieved."));
    }

    [HttpPost("{itemKey}/verify")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ApiResponse<VerifySkinForCheckoutResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> VerifySkinForCheckout(
        string itemKey,
        [FromBody] VerifySkinForCheckoutRequest? request = null)
    {
        // Query directly from DB (bypass IMemoryCache) to prevent stale catalog checks before checkout.
        var skin = await _skinRepository.GetByKeyAsync(itemKey);
        if (skin is null || !skin.IsActiveForPurchase())
        {
            return Ok(ApiResponse<VerifySkinForCheckoutResponse>.Ok(new VerifySkinForCheckoutResponse
            {
                CanPurchase = false,
                Message = Skin.ChangedOrUnavailableMessage
            }, Skin.ChangedOrUnavailableMessage));
        }

        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!string.IsNullOrWhiteSpace(userId))
        {
            var user = await _userRepository.GetByIdAsync(userId);
            if (user != null)
            {
                await _userRepository.EnsureUserHasDefaultSkinAsync(user);
                if (user.OwnedItemKeys != null &&
                    user.OwnedItemKeys.Any(k => string.Equals(k, skin.ItemKey, StringComparison.OrdinalIgnoreCase)))
                {
                    return Ok(ApiResponse<VerifySkinForCheckoutResponse>.Ok(new VerifySkinForCheckoutResponse
                    {
                        CanPurchase = false,
                        Message = Skin.ChangedOrUnavailableMessage
                    }, Skin.ChangedOrUnavailableMessage));
                }
            }
        }

        if (request != null && skin.HasChangedSince(request.ExpectedPrice, request.ExpectedUpdatedAt))
        {
            return Ok(ApiResponse<VerifySkinForCheckoutResponse>.Ok(new VerifySkinForCheckoutResponse
            {
                CanPurchase = false,
                Message = Skin.ChangedOrUnavailableMessage
            }, Skin.ChangedOrUnavailableMessage));
        }

        return Ok(ApiResponse<VerifySkinForCheckoutResponse>.Ok(new VerifySkinForCheckoutResponse
        {
            CanPurchase = true,
            Message = "Skin is valid for checkout."
        }, "Skin is valid for checkout."));
    }

    internal static SkinResponse MapToSkinResponse(Skin skin, bool owned)
    {
        var imageUrls = (skin.ImageUrls ?? new List<string>())
            .Where(u => !string.IsNullOrWhiteSpace(u))
            .Select(u => u.Trim())
            .ToList();

        if (imageUrls.Count == 0 && !string.IsNullOrWhiteSpace(skin.ImageUrl))
        {
            imageUrls.Add(skin.ImageUrl.Trim());
        }

        return new SkinResponse
        {
            Id = skin.Id ?? string.Empty,
            ItemKey = skin.ItemKey,
            Name = skin.Name,
            Category = skin.Category,
            Price = skin.Price,
            Description = skin.Description,
            Owned = owned,
            ImagePlaceholderText = skin.ImagePlaceholderText ?? $"[3D SKIN: {skin.ItemKey}]",
            ImageUrl = imageUrls.FirstOrDefault() ?? skin.ImageUrl,
            ImageUrls = imageUrls,
            Status = skin.Status,
            SalesCount = skin.SalesCount,
            Revenue = skin.Revenue,
            UpdatedAt = skin.UpdatedAt ?? skin.CreatedAt
        };
    }
}
