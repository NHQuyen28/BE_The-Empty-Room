using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.CoreAPI.Controllers;

[ApiController]
[Route("api/news")]
public class NewsController : ControllerBase
{
    private static readonly HashSet<string> AllowedCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        "all", "patch", "devlog"
    };

    private readonly INewsRepository _newsRepository;
    private readonly IMemoryCache? _cache;

    public NewsController(INewsRepository newsRepository, IMemoryCache? cache = null)
    {
        _newsRepository = newsRepository;
        _cache = cache;
    }

    [HttpGet]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ApiResponse<List<NewsPostResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPublishedNews([FromQuery] string? category = null)
    {
        var normalizedCategory = string.IsNullOrWhiteSpace(category)
            ? "all"
            : category.Trim().ToLowerInvariant();

        // Whitelist category before creating an IMemoryCache key to prevent cache-key flooding / memory exhaustion.
        if (!AllowedCategories.Contains(normalizedCategory))
        {
            return Ok(ApiResponse<List<NewsPostResponse>>.Ok(
                new List<NewsPostResponse>(),
                "Public news retrieved successfully."));
        }

        var cacheKey = $"ter_public_news_{normalizedCategory}";
        var queryCategory = string.IsNullOrWhiteSpace(category) ? null : normalizedCategory;

        List<NewsPost> newsPosts;
        if (_cache != null)
        {
            newsPosts = await _cache.GetOrCreateAsync(cacheKey, async entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(3);
                return await _newsRepository.GetPublishedAsync(queryCategory);
            }) ?? new List<NewsPost>();
        }
        else
        {
            newsPosts = await _newsRepository.GetPublishedAsync(queryCategory);
        }

        var response = newsPosts.Select(MapToNewsResponse).ToList();
        return Ok(ApiResponse<List<NewsPostResponse>>.Ok(response, "Public news retrieved successfully."));
    }

    [HttpGet("{id}")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ApiResponse<NewsPostResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetNewsDetail(string id)
    {
        var post = await _newsRepository.GetPublishedByIdAndIncrementViewsAsync(id);
        if (post == null)
        {
            return NotFound(ApiResponse<object>.Fail($"Bài viết '{id}' không tồn tại hoặc chưa được công khai."));
        }

        return Ok(ApiResponse<NewsPostResponse>.Ok(MapToNewsResponse(post), "News detail retrieved successfully."));
    }

    [NonAction]
    public Task<IActionResult> GetNewsById(string id) => GetNewsDetail(id);

    private static NewsPostResponse MapToNewsResponse(NewsPost post)
    {
        return new NewsPostResponse
        {
            Id = post.Id ?? string.Empty,
            Title = post.Title,
            Category = post.Category,
            Author = post.Author,
            AuthorRole = post.AuthorRole,
            Summary = post.Summary,
            BodyText = post.BodyText,
            ImageUrl = post.ImageUrl,
            Status = post.Status,
            Pinned = post.Pinned,
            ViewsCount = post.ViewsCount,
            CreatedAt = post.CreatedAt,
            UpdatedAt = post.UpdatedAt
        };
    }
}
