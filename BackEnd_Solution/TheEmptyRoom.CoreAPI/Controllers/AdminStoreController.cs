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
[Route("api/admin/store")]
public class AdminStoreController : ControllerBase
{
    private readonly ISkinRepository _skinRepository;
    private readonly IPaymentRepository _paymentRepository;
    private readonly IMemoryCache? _cache;

    public AdminStoreController(
        ISkinRepository skinRepository,
        IPaymentRepository paymentRepository,
        IMemoryCache? cache = null)
    {
        _skinRepository = skinRepository;
        _paymentRepository = paymentRepository;
        _cache = cache;
    }

    [HttpGet("stats")]
    [ProducesResponseType(typeof(ApiResponse<AdminStoreStatsResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetStoreStats()
    {
        var allPayments = await _paymentRepository.GetAllPaymentsAsync();
        var allSkins = await _skinRepository.GetAllAsync();

        var totalRevenue = allPayments
            .Where(p => PaymentStatus.IsSuccess(p.Status))
            .Sum(p => p.Amount);

        var activeSkins = allSkins.Count(s => string.Equals(s.Status, "active", StringComparison.OrdinalIgnoreCase));

        var response = new AdminStoreStatsResponse
        {
            TotalRevenue = totalRevenue,
            TotalOrders = allPayments.Count,
            ActiveSkinsCount = activeSkins,
            TotalSkinsCount = allSkins.Count
        };

        return Ok(ApiResponse<AdminStoreStatsResponse>.Ok(response, "Store stats retrieved successfully."));
    }

    [HttpGet("orders")]
    [ProducesResponseType(typeof(ApiResponse<PagedResponse<PaymentResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetOrders(
        [FromQuery] int page = 1,
        [FromQuery] int limit = 10,
        [FromQuery] string? search = null,
        [FromQuery] string? status = null)
    {
        if (page < 1) page = 1;
        if (limit < 1 || limit > 100) limit = 10;

        var (payments, totalCount) = await _paymentRepository.GetOrdersAsync(page, limit, search, status);

        var orderResponses = payments.Select(p => new PaymentResponse
        {
            Id = p.Id ?? string.Empty,
            UserId = p.UserId,
            Username = p.Username,
            UserEmail = p.UserEmail,
            ItemKey = p.ItemKey,
            ItemName = p.ItemName,
            OrderCode = p.OrderCode,
            Amount = p.Amount,
            PaymentGateway = p.PaymentGateway,
            Description = p.Description,
            CheckoutUrl = p.CheckoutUrl,
            Status = p.Status,
            TransactionRef = p.TransactionRef,
            CreatedAt = p.CreatedAt,
            PaidAt = p.PaidAt,
            Note = p.Note
        }).ToList();

        var pagedResponse = PagedResponse<PaymentResponse>.Create(orderResponses, page, limit, totalCount);

        return Ok(ApiResponse<PagedResponse<PaymentResponse>>.Ok(pagedResponse, "Orders retrieved successfully."));
    }

    [HttpPut("orders/{id}/cancel")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CancelOrder(string id, [FromBody] string? note = null)
    {
        var success = await _paymentRepository.CancelOrderAsync(id, note ?? "Admin hủy đơn hàng thủ công");
        if (!success)
        {
            return NotFound(ApiResponse<object>.Fail($"Không tìm thấy đơn hàng '{id}' hoặc không thể hủy."));
        }

        return Ok(ApiResponse<object>.Ok(null, $"Đơn hàng '{id}' đã được hủy thành công."));
    }

    [HttpPost("skins")]
    [ProducesResponseType(typeof(ApiResponse<SkinResponse>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> CreateSkin([FromBody] CreateSkinRequest request)
    {
        var normalizedKey = request.ItemKey.Trim().ToLowerInvariant();
        var existing = await _skinRepository.GetByKeyAsync(normalizedKey);
        if (existing != null)
        {
            return BadRequest(ApiResponse<object>.Fail($"Skin với mã '{normalizedKey}' đã tồn tại."));
        }

        var normalizedUrls = NormalizeImageUrls(request.ImageUrls, request.ImageUrl);
        if (normalizedUrls.Count < 1 || normalizedUrls.Count > 4)
        {
            return BadRequest(ApiResponse<object>.Fail("Mỗi skin cần từ 1 đến 4 hình ảnh minh họa."));
        }

        var skin = new Skin
        {
            ItemKey = normalizedKey,
            Name = request.Name,
            Category = request.Category,
            Price = request.Price,
            Description = request.Description,
            ImageUrls = normalizedUrls,
            ImageUrl = normalizedUrls[0],
            ImagePlaceholderText = request.ImagePlaceholderText ?? $"[SKIN: {normalizedKey}]",
            Status = request.Status.ToLowerInvariant(),
            SalesCount = 0,
            Revenue = 0,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        var created = await _skinRepository.CreateAsync(skin);
        InvalidateActiveSkinsCache();

        return StatusCode(StatusCodes.Status201Created, ApiResponse<SkinResponse>.Ok(MapToSkinResponse(created), "Skin đã được tạo thành công."));
    }

    [HttpPut("skins/{id}")]
    [ProducesResponseType(typeof(ApiResponse<SkinResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateSkin(string id, [FromBody] UpdateSkinRequest request)
    {
        var skin = await _skinRepository.GetByIdAsync(id);
        if (skin == null)
        {
            return NotFound(ApiResponse<object>.Fail($"Skin với ID '{id}' không tồn tại."));
        }

        if (request.ImageUrls != null || request.ImageUrl != null)
        {
            var normalizedUrls = NormalizeImageUrls(request.ImageUrls, request.ImageUrl);
            if (normalizedUrls.Count < 1 || normalizedUrls.Count > 4)
            {
                return BadRequest(ApiResponse<object>.Fail("Mỗi skin cần từ 1 đến 4 hình ảnh minh họa."));
            }

            skin.ImageUrls = normalizedUrls;
            skin.ImageUrl = normalizedUrls[0];
        }

        if (!string.IsNullOrWhiteSpace(request.Name)) skin.Name = request.Name;
        if (!string.IsNullOrWhiteSpace(request.Category)) skin.Category = request.Category;
        if (request.Price.HasValue) skin.Price = request.Price.Value;
        if (!string.IsNullOrWhiteSpace(request.Description)) skin.Description = request.Description;
        if (request.ImagePlaceholderText != null) skin.ImagePlaceholderText = request.ImagePlaceholderText;
        if (!string.IsNullOrWhiteSpace(request.Status)) skin.Status = request.Status.ToLowerInvariant();

        skin.UpdatedAt = DateTime.UtcNow;
        await _skinRepository.UpdateAsync(skin);
        InvalidateActiveSkinsCache();

        return Ok(ApiResponse<SkinResponse>.Ok(MapToSkinResponse(skin), "Skin đã được cập nhật thành công."));
    }

    [HttpPatch("skins/{id}/status")]
    [ProducesResponseType(typeof(ApiResponse<SkinResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ToggleSkinStatus(string id, [FromBody] SkinStatusRequest? request)
    {
        var skin = await _skinRepository.GetByIdAsync(id);
        if (skin == null)
        {
            return NotFound(ApiResponse<object>.Fail($"Skin với ID '{id}' không tồn tại."));
        }

        if (!string.IsNullOrWhiteSpace(request?.Status))
        {
            skin.Status = request.Status.ToLowerInvariant();
        }
        else
        {
            skin.Status = skin.Status == "active" ? "hidden" : "active";
        }

        skin.UpdatedAt = DateTime.UtcNow;
        await _skinRepository.UpdateAsync(skin);
        InvalidateActiveSkinsCache();

        return Ok(ApiResponse<SkinResponse>.Ok(MapToSkinResponse(skin), $"Trạng thái Skin đã chuyển sang '{skin.Status}'."));
    }

    [HttpDelete("skins/{id}")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteSkin(string id)
    {
        var skin = await _skinRepository.GetByIdAsync(id);
        if (skin == null)
        {
            return NotFound(ApiResponse<object>.Fail($"Skin với ID '{id}' không tồn tại."));
        }

        await _skinRepository.DeleteAsync(id);
        InvalidateActiveSkinsCache();
        return Ok(ApiResponse<object>.Ok(null, $"Đã xóa skin '{skin.Name}' ({skin.ItemKey})."));
    }

    private void InvalidateActiveSkinsCache()
    {
        _cache?.Remove(SkinsController.ActiveSkinsCacheKey);
    }

    private static List<string> NormalizeImageUrls(List<string>? imageUrls, string? imageUrl)
    {
        var result = (imageUrls ?? new List<string>())
            .Where(u => !string.IsNullOrWhiteSpace(u))
            .Select(u => u.Trim())
            .ToList();

        if (result.Count == 0 && !string.IsNullOrWhiteSpace(imageUrl))
        {
            result.Add(imageUrl.Trim());
        }

        return result;
    }

    private static SkinResponse MapToSkinResponse(Skin skin)
    {
        return SkinsController.MapToSkinResponse(skin, owned: false);
    }
}
