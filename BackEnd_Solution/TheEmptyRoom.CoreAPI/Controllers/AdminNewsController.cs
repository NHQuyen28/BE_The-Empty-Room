using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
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

    public AdminNewsController(INewsRepository newsRepository)
    {
        _newsRepository = newsRepository;
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<List<NewsPostResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAllNews(
        [FromQuery] string? category = null,
        [FromQuery] string? status = null,
        [FromQuery] string? search = null)
    {
        var newsPosts = await _newsRepository.GetAllAsync(category, status, search);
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
        var adminUsername = User.FindFirstValue(ClaimTypes.Name) ?? "Admin";

        var post = new NewsPost
        {
            Title = request.Title,
            Subtitle = request.Subtitle,
            Category = request.Category.ToLowerInvariant(),
            Author = !string.IsNullOrWhiteSpace(request.Author) ? request.Author : "Ban Quản Trị TER",
            AuthorRole = !string.IsNullOrWhiteSpace(request.AuthorRole) ? request.AuthorRole : "Admin",
            ReadTime = !string.IsNullOrWhiteSpace(request.ReadTime) ? request.ReadTime : "3 PHÚT ĐỌC",
            Summary = request.Summary,
            BodyText = request.BodyText,
            ImageUrl = request.ImageUrl,
            Status = string.Equals(request.Status, "published", StringComparison.OrdinalIgnoreCase) ? "published" : "draft",
            Pinned = request.Pinned,
            ViewsCount = 0,
            LastEditedBy = adminUsername,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        var created = await _newsRepository.CreateAsync(post);
        return StatusCode(StatusCodes.Status201Created, ApiResponse<NewsPostResponse>.Ok(MapToNewsResponse(created), "Bài viết đã được tạo thành công."));
    }

    [HttpPut("{id}")]
    [ProducesResponseType(typeof(ApiResponse<NewsPostResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateNews(string id, [FromBody] UpdateNewsPostRequest request)
    {
        var post = await _newsRepository.GetByIdAsync(id);
        if (post == null)
        {
            return NotFound(ApiResponse<object>.Fail($"Bài viết với ID '{id}' không tồn tại."));
        }

        var adminUsername = User.FindFirstValue(ClaimTypes.Name) ?? "Admin";

        if (!string.IsNullOrWhiteSpace(request.Title)) post.Title = request.Title;
        if (request.Subtitle != null) post.Subtitle = request.Subtitle;
        if (!string.IsNullOrWhiteSpace(request.Category)) post.Category = request.Category.ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(request.Author)) post.Author = request.Author;
        if (!string.IsNullOrWhiteSpace(request.AuthorRole)) post.AuthorRole = request.AuthorRole;
        if (!string.IsNullOrWhiteSpace(request.ReadTime)) post.ReadTime = request.ReadTime;
        if (!string.IsNullOrWhiteSpace(request.Summary)) post.Summary = request.Summary;
        if (!string.IsNullOrWhiteSpace(request.BodyText)) post.BodyText = request.BodyText;
        if (request.ImageUrl != null) post.ImageUrl = request.ImageUrl;
        if (!string.IsNullOrWhiteSpace(request.Status)) post.Status = request.Status.ToLowerInvariant();
        if (request.Pinned.HasValue) post.Pinned = request.Pinned.Value;

        post.UpdatedAt = DateTime.UtcNow;
        post.LastEditedBy = adminUsername;

        await _newsRepository.UpdateAsync(post);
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
            ? request.Status.ToLowerInvariant()
            : (post.Status == "published" ? "draft" : "published");

        if (targetStatus != "published" && targetStatus != "draft")
        {
            return BadRequest(ApiResponse<object>.Fail("Trạng thái bài viết không hợp lệ. Chỉ chấp nhận 'published' hoặc 'draft'."));
        }

        await _newsRepository.UpdateStatusAsync(id, targetStatus);
        post.Status = targetStatus;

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
        return Ok(ApiResponse<object>.Ok(null, $"Đã xóa bài viết '{post.Title}'."));
    }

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
