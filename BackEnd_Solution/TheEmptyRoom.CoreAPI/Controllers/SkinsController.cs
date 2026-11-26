using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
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
    private const string ActiveSkinsCacheKey = "ter_active_skins";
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
    public async Task<IActionResult> GetActiveSkins([FromQuery] string? rarity)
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

        if (!string.IsNullOrWhiteSpace(rarity) && !string.Equals(rarity, "all", StringComparison.OrdinalIgnoreCase))
        {
            skins = skins.Where(s => string.Equals(s.Rarity, rarity, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        List<string> ownedKeys = new();
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!string.IsNullOrWhiteSpace(userId))
        {
            var user = await _userRepository.GetByIdAsync(userId);
            if (user?.OwnedItemKeys != null)
            {
                ownedKeys = user.OwnedItemKeys;
            }
        }

        var response = skins.Select(skin => new SkinResponse
        {
            Id = skin.Id ?? string.Empty,
            ItemKey = skin.ItemKey,
            Name = skin.Name,
            Category = skin.Category,
            Rarity = skin.Rarity,
            Price = skin.Price,
            Description = skin.Description,
            Lore = skin.Lore ?? string.Empty,
            Features = skin.Features ?? new List<string>(),
            Owned = ownedKeys.Contains(skin.ItemKey),
            ImagePlaceholderText = skin.ImagePlaceholderText ?? $"[3D SKIN: {skin.ItemKey}]",
            ImageUrl = skin.ImageUrl,
            Status = skin.Status
        }).ToList();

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
            if (user?.OwnedItemKeys != null && user.OwnedItemKeys.Contains(skin.ItemKey))
            {
                isOwned = true;
            }
        }

        var response = new SkinResponse
        {
            Id = skin.Id ?? string.Empty,
            ItemKey = skin.ItemKey,
            Name = skin.Name,
            Category = skin.Category,
            Rarity = skin.Rarity,
            Price = skin.Price,
            Description = skin.Description,
            Lore = skin.Lore ?? string.Empty,
            Features = skin.Features ?? new List<string>(),
            Owned = isOwned,
            ImagePlaceholderText = skin.ImagePlaceholderText ?? $"[3D SKIN: {skin.ItemKey}]",
            ImageUrl = skin.ImageUrl,
            Status = skin.Status
        };

        return Ok(ApiResponse<SkinResponse>.Ok(response, "Skin details retrieved."));
    }
}
