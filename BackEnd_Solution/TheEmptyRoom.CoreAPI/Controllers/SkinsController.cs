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
    public const string ActiveSkinsCacheKey = StoreCacheKeys.ActiveSkins;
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
    [ProducesResponseType(typeof(ApiResponse<List<PublicSkinResponse>>), StatusCodes.Status200OK)]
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

        var response = skins.Select(skin => MapToPublicSkinResponse(
            skin,
            ownedKeys.Any(k => string.Equals(k, skin.ItemKey, StringComparison.OrdinalIgnoreCase))
        )).ToList();

        return Ok(ApiResponse<List<PublicSkinResponse>>.Ok(response, "Skins retrieved successfully."));
    }

    [HttpGet("{itemKey}")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ApiResponse<PublicSkinResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetSkinByKey(string itemKey)
    {
        var skin = await _skinRepository.GetByKeyAsync(itemKey);
        if (skin is null)
            return NotFound(ApiResponse<object>.Fail($"Skin '{itemKey}' not found."));

        var isOwned = false;
        var isAdmin = User.IsInRole("admin") || User.IsInRole("ADMIN");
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

        // Hide non-active skins from guests and non-admin users who do not own the skin.
        if (!skin.IsActiveForPurchase() && !isAdmin && !isOwned)
        {
            return NotFound(ApiResponse<object>.Fail($"Skin '{itemKey}' not found."));
        }

        var response = MapToPublicSkinResponse(skin, isOwned);

        return Ok(ApiResponse<PublicSkinResponse>.Ok(response, "Skin details retrieved."));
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

        if (request != null && skin.HasChangedSince(request.ExpectedPrice, request.ExpectedVersion, request.ExpectedUpdatedAt))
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

    internal static PublicSkinResponse MapToPublicSkinResponse(Skin skin, bool owned)
    {
        var imageUrls = NormalizeSkinImages(skin);

        return new PublicSkinResponse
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
            SortOrder = skin.SortOrder,
            Version = skin.Version,
            UpdatedAt = skin.UpdatedAt ?? skin.CreatedAt
        };
    }

    internal static SkinResponse MapToAdminSkinResponse(Skin skin, bool owned = false)
    {
        var imageUrls = NormalizeSkinImages(skin);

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
            SortOrder = skin.SortOrder,
            Version = skin.Version,
            SalesCount = skin.SalesCount,
            Revenue = skin.Revenue,
            CreatedAt = skin.CreatedAt,
            UpdatedAt = skin.UpdatedAt ?? skin.CreatedAt
        };
    }

    private static List<string> NormalizeSkinImages(Skin skin)
    {
        var imageUrls = (skin.ImageUrls ?? new List<string>())
            .Where(u => !string.IsNullOrWhiteSpace(u))
            .Select(u => u.Trim())
            .ToList();

        if (imageUrls.Count == 0 && !string.IsNullOrWhiteSpace(skin.ImageUrl))
        {
            imageUrls.Add(skin.ImageUrl.Trim());
        }

        return imageUrls;
    }
}
