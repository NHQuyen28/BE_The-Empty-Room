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
[Authorize(Roles = "admin,ADMIN")]
[Route("api/admin/news")]
public class AdminNewsController : ControllerBase
{
    private readonly INewsRepository _newsRepository;
    private readonly IMemoryCache? _cache;
    private readonly IAdminAuditLogRepository? _auditLogRepository;

    public AdminNewsController(
        INewsRepository newsRepository,
        IMemoryCache? cache = null,
        IAdminAuditLogRepository? auditLogRepository = null)
    {
        _newsRepository = newsRepository;
        _cache = cache;
        _auditLogRepository = auditLogRepository;
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<List<NewsPostResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAllNews(
        [FromQuery] string? category = null,
        [FromQuery] string? status = null,
        [FromQuery] string? search = null,
        [FromQuery] int page = 1,
        [FromQuery] int limit = 50)
    {
        var safePage = page < 1 ? 1 : page;
        var safeLimit = limit < 1 ? 50 : Math.Min(limit, 100);

        var (newsPosts, totalCount) = await _newsRepository.GetPagedAsync(category, status, search, safePage, safeLimit);

        if (Response?.Headers != null)
        {
            Response.Headers["X-Total-Count"] = totalCount.ToString();
            Response.Headers["X-Page"] = safePage.ToString();
            Response.Headers["X-Limit"] = safeLimit.ToString();
            Response.Headers["X-Total-Pages"] = ((int)Math.Ceiling(totalCount / (double)safeLimit)).ToString();
        }

        var response = newsPosts.Select(MapToNewsResponse).ToList();
        return Ok(ApiResponse<List<NewsPostResponse>>.Ok(response, "News posts retrieved successfully."));
    }

    [HttpGet("{id}")]
    [ProducesResponseType(typeof(ApiResponse<NewsPostResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetNewsById(string id)
    {
        var post = await _newsRepository.GetByIdAsync(id);
        if (post == null)
        {
            return NotFound(ApiResponse<object>.Fail($"Bài viết với ID '{id}' không tồn tại."));
        }

        return Ok(ApiResponse<NewsPostResponse>.Ok(MapToNewsResponse(post), "News post retrieved successfully."));
    }

    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<NewsPostResponse>), StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateNews([FromBody] CreateNewsPostRequest request)
    {
        var post = new NewsPost
        {
            Title = request.Title,
            Category = request.Category.ToLowerInvariant(),
            Author = !string.IsNullOrWhiteSpace(request.Author) ? request.Author : "Ban Quản Trị TER",
            AuthorRole = !string.IsNullOrWhiteSpace(request.AuthorRole) ? request.AuthorRole : "Admin",
            Summary = request.Summary,
            BodyText = request.BodyText,
            ImageUrl = request.ImageUrl,
            Status = string.Equals(request.Status, "published", StringComparison.OrdinalIgnoreCase) ? "published" : "draft",
            Pinned = request.Pinned,
            ViewsCount = 0,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        var created = await _newsRepository.CreateAsync(post);
        InvalidatePublicNewsCache(created.Category);
        await WriteAuditLogAsync(AdminAuditActions.CreateNews, created.Id ?? string.Empty, $"title={created.Title}; status={created.Status}");
        return StatusCode(StatusCodes.Status201Created, ApiResponse<NewsPostResponse>.Ok(MapToNewsResponse(created), "Bài viết đã được tạo thành công."));
    }

    [HttpPut("{id}")]
    [ProducesResponseType(typeof(ApiResponse<NewsPostResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateNews(string id, [FromBody] UpdateNewsPostRequest request)
    {
        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            var normalizedStatus = request.Status.Trim().ToLowerInvariant();
            if (normalizedStatus != "published" && normalizedStatus != "draft")
            {
                return BadRequest(ApiResponse<object>.Fail(
                    "Trạng thái bài viết không hợp lệ. Chỉ chấp nhận 'published' hoặc 'draft'.",
                    errorCode: AuthErrorCodes.NewsInvalidStatus));
            }
        }

        var post = await _newsRepository.GetByIdAsync(id);
        if (post == null)
        {
            return NotFound(ApiResponse<object>.Fail($"Bài viết với ID '{id}' không tồn tại."));
        }

        var previousCategory = post.Category;
        if (!string.IsNullOrWhiteSpace(request.Title)) post.Title = request.Title;
        if (!string.IsNullOrWhiteSpace(request.Category)) post.Category = request.Category.Trim().ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(request.Author)) post.Author = request.Author;
        if (!string.IsNullOrWhiteSpace(request.AuthorRole)) post.AuthorRole = request.AuthorRole;
        if (!string.IsNullOrWhiteSpace(request.Summary)) post.Summary = request.Summary;
        if (!string.IsNullOrWhiteSpace(request.BodyText)) post.BodyText = request.BodyText;
        if (request.ImageUrl != null) post.ImageUrl = request.ImageUrl;
        if (!string.IsNullOrWhiteSpace(request.Status)) post.Status = request.Status.Trim().ToLowerInvariant();
        if (request.Pinned.HasValue) post.Pinned = request.Pinned.Value;

        post.UpdatedAt = DateTime.UtcNow;

        await _newsRepository.UpdateAsync(post);
        InvalidatePublicNewsCache(previousCategory, post.Category);
        await WriteAuditLogAsync(AdminAuditActions.UpdateNews, id, $"title={post.Title}; status={post.Status}; category={post.Category}");
        return Ok(ApiResponse<NewsPostResponse>.Ok(MapToNewsResponse(post), "Bài viết đã được cập nhật thành công."));
    }

    [HttpPatch("{id}/pin")]
    [ProducesResponseType(typeof(ApiResponse<NewsPostResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> TogglePin(string id, [FromBody] NewsPinRequest? request)
    {
        var post = await _newsRepository.GetByIdAsync(id);
        if (post == null)
        {
            return NotFound(ApiResponse<object>.Fail($"Bài viết với ID '{id}' không tồn tại."));
        }

        var targetPinned = request?.Pinned ?? !post.Pinned;
        await _newsRepository.UpdatePinStatusAsync(id, targetPinned);
        post.Pinned = targetPinned;
        InvalidatePublicNewsCache(post.Category);
        await WriteAuditLogAsync(AdminAuditActions.UpdateNews, id, $"pinned={targetPinned}");

        var message = targetPinned ? "Đã ghim bài viết lên đầu trang chủ." : "Đã bỏ ghim bài viết.";
        return Ok(ApiResponse<NewsPostResponse>.Ok(MapToNewsResponse(post), message));
    }

    [HttpPatch("{id}/status")]
    [ProducesResponseType(typeof(ApiResponse<NewsPostResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ToggleStatus(string id, [FromBody] NewsStatusRequest? request)
    {
        var post = await _newsRepository.GetByIdAsync(id);
        if (post == null)
        {
            return NotFound(ApiResponse<object>.Fail($"Bài viết với ID '{id}' không tồn tại."));
        }

        var targetStatus = !string.IsNullOrWhiteSpace(request?.Status)
            ? request.Status.Trim().ToLowerInvariant()
            : (post.Status == "published" ? "draft" : "published");

        if (targetStatus != "published" && targetStatus != "draft")
        {
            return BadRequest(ApiResponse<object>.Fail(
                "Trạng thái bài viết không hợp lệ. Chỉ chấp nhận 'published' hoặc 'draft'.",
                errorCode: AuthErrorCodes.NewsInvalidStatus));
        }

        await _newsRepository.UpdateStatusAsync(id, targetStatus);
        post.Status = targetStatus;
        InvalidatePublicNewsCache(post.Category);
        await WriteAuditLogAsync(AdminAuditActions.UpdateNews, id, $"status={targetStatus}");

        return Ok(ApiResponse<NewsPostResponse>.Ok(MapToNewsResponse(post), $"Trạng thái bài viết đã chuyển sang '{targetStatus}'."));
    }

    [HttpDelete("{id}")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteNews(string id)
    {
        var post = await _newsRepository.GetByIdAsync(id);
        if (post == null)
        {
            return NotFound(ApiResponse<object>.Fail($"Bài viết với ID '{id}' không tồn tại."));
        }

        await _newsRepository.DeleteAsync(id);
        InvalidatePublicNewsCache(post.Category);
        await WriteAuditLogAsync(AdminAuditActions.DeleteNews, id, $"title={post.Title}; category={post.Category}");
        return Ok(ApiResponse<object>.Ok(null, $"Đã xóa bài viết '{post.Title}'."));
    }

    private async Task WriteAuditLogAsync(string action, string targetId, string details)
    {
        if (_auditLogRepository == null) return;

        await _auditLogRepository.CreateAsync(new AdminAuditLog
        {
            AdminId = User?.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system",
            AdminUsername = User?.FindFirstValue(ClaimTypes.Name) ?? "admin",
            Action = action,
            TargetUserId = targetId,
            Details = details,
            CreatedAt = DateTime.UtcNow
        });
    }

    private void InvalidatePublicNewsCache(params string?[] categories)
    {
        if (_cache == null) return;

        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ter_public_news_all",
            "ter_public_news_patch",
            "ter_public_news_devlog"
        };

        foreach (var category in categories)
        {
            if (!string.IsNullOrWhiteSpace(category))
            {
                keys.Add($"ter_public_news_{category.Trim().ToLowerInvariant()}");
            }
        }

        foreach (var key in keys)
        {
            _cache.Remove(key);
        }
    }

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
