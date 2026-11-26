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
        var cacheKey = $"ter_public_news_{category?.ToLowerInvariant() ?? "all"}";
        List<NewsPost> newsPosts;
        if (_cache != null)
        {
            newsPosts = await _cache.GetOrCreateAsync(cacheKey, async entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(3);
                return await _newsRepository.GetPublishedAsync(category);
            }) ?? new List<NewsPost>();
        }
        else
        {
            newsPosts = await _newsRepository.GetPublishedAsync(category);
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
            Subtitle = post.Subtitle,
            Category = post.Category,
            Author = post.Author,
            AuthorRole = post.AuthorRole,
            ReadTime = post.ReadTime,
            Summary = post.Summary,
            BodyText = post.BodyText,
            ImageUrl = post.ImageUrl,
            Status = post.Status,
            Pinned = post.Pinned,
            ViewsCount = post.ViewsCount,
            LastEditedBy = post.LastEditedBy,
            CreatedAt = post.CreatedAt,
            UpdatedAt = post.UpdatedAt,
            Date = post.CreatedAt.ToString("yyyy-MM-dd")
        };
    }
}
