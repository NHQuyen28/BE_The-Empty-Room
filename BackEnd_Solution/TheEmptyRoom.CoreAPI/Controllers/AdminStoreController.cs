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
[Route("api/admin/store")]
public class AdminStoreController : ControllerBase
{
    public const string AdminStoreStatsCacheKey = StoreCacheKeys.AdminStoreStats;
    private const decimal MinSkinPriceVnd = 2000m;
    private const decimal MaxSkinPriceVnd = 100000000m;

    private readonly ISkinRepository _skinRepository;
    private readonly IPaymentRepository _paymentRepository;
    private readonly IMemoryCache? _cache;
    private readonly IPayOSPaymentService? _paymentService;
    private readonly IAdminAuditLogRepository? _auditLogRepository;

    public AdminStoreController(
        ISkinRepository skinRepository,
        IPaymentRepository paymentRepository,
        IMemoryCache? cache = null,
        IPayOSPaymentService? paymentService = null,
        IAdminAuditLogRepository? auditLogRepository = null)
    {
        _skinRepository = skinRepository;
        _paymentRepository = paymentRepository;
        _cache = cache;
        _paymentService = paymentService;
        _auditLogRepository = auditLogRepository;
    }

    [HttpGet("stats")]
    [ProducesResponseType(typeof(ApiResponse<AdminStoreStatsResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetStoreStats()
    {
        AdminStoreStatsResponse response;
        if (_cache != null)
        {
            response = await _cache.GetOrCreateAsync(AdminStoreStatsCacheKey, async entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(45);
                return await ComputeStoreStatsFromDbAsync();
            }) ?? new AdminStoreStatsResponse();
        }
        else
        {
            response = await ComputeStoreStatsFromDbAsync();
        }

        return Ok(ApiResponse<AdminStoreStatsResponse>.Ok(response, "Store stats retrieved successfully."));
    }

    private async Task<AdminStoreStatsResponse> ComputeStoreStatsFromDbAsync()
    {
        var paymentStats = await _paymentRepository.GetStoreStatsAsync();
        var (activeSkinsCount, totalSkinsCount) = await _skinRepository.GetSkinCountsAsync();

        return new AdminStoreStatsResponse
        {
            TotalRevenue = paymentStats.TotalRevenue,
            TotalOrders = paymentStats.TotalOrders,
            SuccessOrders = paymentStats.SuccessOrders,
            PendingOrders = paymentStats.PendingOrders,
            CancelledOrders = paymentStats.CancelledOrders,
            FailedOrders = paymentStats.FailedOrders,
            ActiveSkinsCount = activeSkinsCount,
            TotalSkinsCount = totalSkinsCount
        };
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
            ExpiryTime = p.ExpiryTime ?? p.GetEffectiveExpiryTime(),
            PaidAt = p.PaidAt,
            Note = p.Note
        }).ToList();

        var pagedResponse = PagedResponse<PaymentResponse>.Create(orderResponses, page, limit, totalCount);

        return Ok(ApiResponse<PagedResponse<PaymentResponse>>.Ok(pagedResponse, "Orders retrieved successfully."));
    }

    [HttpPut("orders/{id}/cancel")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CancelOrder(string id, [FromBody] string? note = null)
    {
        var cancelNote = note ?? "Admin hủy đơn hàng thủ công";
        var success = await _paymentRepository.CancelOrderAsync(id, cancelNote);
        if (!success)
        {
            Payment? existingOrder = long.TryParse(id, out var parsedOrderCode)
                ? await _paymentRepository.GetByOrderCodeAsync(parsedOrderCode)
                : await _paymentRepository.GetByIdAsync(id);

            if (existingOrder is null)
            {
                return NotFound(ApiResponse<object>.Fail($"Không tìm thấy đơn hàng '{id}'."));
            }

            return Conflict(ApiResponse<object>.Fail(
                $"Đơn hàng '{id}' đang ở trạng thái cuối '{existingOrder.Status}' và không thể hủy.",
                errorCode: AuthErrorCodes.OrderAlreadyTerminal));
        }

        InvalidateStoreStatsCache();
        _cache?.Remove(StoreCacheKeys.AdminDashboardKpis);

        // Best-effort cancellation on PayOS gateway (outside any DB transaction).
        if (_paymentService?.IsConfigured == true)
        {
            long? orderCode = long.TryParse(id, out var parsed)
                ? parsed
                : (await _paymentRepository.GetByIdAsync(id))?.OrderCode;

            if (orderCode.HasValue)
            {
                await _paymentService.CancelPayOSLinkAsync(orderCode.Value, cancelNote);
            }
        }

        await WriteAuditLogAsync(AdminAuditActions.CancelOrder, id, reason: cancelNote);

        return Ok(ApiResponse<object>.Ok(null, $"Đơn hàng '{id}' đã được hủy thành công."));
    }

    [HttpGet("skins")]
    [ProducesResponseType(typeof(ApiResponse<List<SkinResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetSkins(
        [FromQuery] string? status = "all",
        [FromQuery] string? search = null,
        [FromQuery] int page = 1,
        [FromQuery] int limit = 50)
    {
        var safePage = page < 1 ? 1 : page;
        var safeLimit = limit < 1 ? 50 : Math.Min(limit, 100);

        var (skins, totalCount) = await _skinRepository.GetPagedAsync(status, search, safePage, safeLimit);

        if (Response?.Headers != null)
        {
            Response.Headers["X-Total-Count"] = totalCount.ToString();
            Response.Headers["X-Page"] = safePage.ToString();
            Response.Headers["X-Limit"] = safeLimit.ToString();
            Response.Headers["X-Total-Pages"] = ((int)Math.Ceiling(totalCount / (double)safeLimit)).ToString();
        }

        var response = skins.Select(MapToSkinResponse).ToList();

        return Ok(ApiResponse<List<SkinResponse>>.Ok(response, "Admin skins retrieved successfully."));
    }

    [HttpPost("skins")]
    [ProducesResponseType(typeof(ApiResponse<SkinResponse>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> CreateSkin([FromBody] CreateSkinRequest request)
    {
        if (request.Price < MinSkinPriceVnd || request.Price > MaxSkinPriceVnd)
        {
            return BadRequest(ApiResponse<object>.Fail(
                $"Giá skin phải nằm trong khoảng {MinSkinPriceVnd:N0} đến {MaxSkinPriceVnd:N0} VND.",
                errorCode: AuthErrorCodes.SkinInvalidPrice));
        }

        var normalizedStatus = string.IsNullOrWhiteSpace(request.Status)
            ? "active"
            : request.Status.Trim().ToLowerInvariant();
        if (!IsValidSkinStatus(normalizedStatus))
        {
            return BadRequest(ApiResponse<object>.Fail(
                "Trạng thái skin chỉ chấp nhận 'active' hoặc 'hidden'.",
                errorCode: AuthErrorCodes.SkinInvalidStatus));
        }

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

        var now = DateTime.UtcNow;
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
            Status = normalizedStatus,
            SortOrder = request.SortOrder,
            Version = 1,
            SalesCount = 0,
            Revenue = 0,
            CreatedAt = now,
            UpdatedAt = now
        };

        var created = await _skinRepository.CreateAsync(skin);
        InvalidateActiveSkinsCache();
        InvalidateStoreStatsCache();
        await WriteAuditLogAsync(AdminAuditActions.CreateSkin, created.Id ?? normalizedKey, details: $"itemKey={normalizedKey}; price={created.Price}; status={created.Status}");

        return StatusCode(StatusCodes.Status201Created, ApiResponse<SkinResponse>.Ok(MapToSkinResponse(created), "Skin đã được tạo thành công."));
    }

    [HttpPut("skins/{id}")]
    [ProducesResponseType(typeof(ApiResponse<SkinResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateSkin(string id, [FromBody] UpdateSkinRequest request)
    {
        if (request.Price.HasValue && (request.Price.Value < MinSkinPriceVnd || request.Price.Value > MaxSkinPriceVnd))
        {
            return BadRequest(ApiResponse<object>.Fail(
                $"Giá skin phải nằm trong khoảng {MinSkinPriceVnd:N0} đến {MaxSkinPriceVnd:N0} VND.",
                errorCode: AuthErrorCodes.SkinInvalidPrice));
        }

        string? normalizedStatus = null;
        if (request.Status != null)
        {
            normalizedStatus = request.Status.Trim().ToLowerInvariant();
            if (!IsValidSkinStatus(normalizedStatus))
            {
                return BadRequest(ApiResponse<object>.Fail(
                    "Trạng thái skin chỉ chấp nhận 'active' hoặc 'hidden'.",
                    errorCode: AuthErrorCodes.SkinInvalidStatus));
            }
        }

        var skin = await _skinRepository.GetByIdAsync(id);
        if (skin == null || string.IsNullOrEmpty(skin.Id))
        {
            return NotFound(ApiResponse<object>.Fail($"Skin với ID '{id}' không tồn tại."));
        }

        List<string>? normalizedUrls = null;
        string? primaryImageUrl = null;
        if (request.ImageUrls != null || request.ImageUrl != null)
        {
            normalizedUrls = NormalizeImageUrls(request.ImageUrls, request.ImageUrl);
            if (normalizedUrls.Count < 1 || normalizedUrls.Count > 4)
            {
                return BadRequest(ApiResponse<object>.Fail("Mỗi skin cần từ 1 đến 4 hình ảnh minh họa."));
            }

            primaryImageUrl = normalizedUrls[0];
        }

        var catalogUpdate = new SkinCatalogUpdate
        {
            Name = !string.IsNullOrWhiteSpace(request.Name) ? request.Name : null,
            Category = !string.IsNullOrWhiteSpace(request.Category) ? request.Category : null,
            Price = request.Price,
            Description = !string.IsNullOrWhiteSpace(request.Description) ? request.Description : null,
            ImageUrls = normalizedUrls,
            ImageUrl = primaryImageUrl,
            ImagePlaceholderText = request.ImagePlaceholderText,
            Status = normalizedStatus,
            SortOrder = request.SortOrder
        };

        // Atomic field-level update + $inc(Version, 1); never overwrites SalesCount or Revenue.
        var updated = await _skinRepository.UpdateCatalogFieldsAsync(skin.Id, catalogUpdate);
        if (updated == null)
        {
            return NotFound(ApiResponse<object>.Fail($"Skin với ID '{id}' không tồn tại."));
        }

        InvalidateActiveSkinsCache();
        InvalidateStoreStatsCache();
        await WriteAuditLogAsync(AdminAuditActions.UpdateSkin, updated.Id ?? skin.Id, details: $"itemKey={updated.ItemKey}; version={updated.Version}; price={updated.Price}; status={updated.Status}");

        return Ok(ApiResponse<SkinResponse>.Ok(MapToSkinResponse(updated), "Skin đã được cập nhật thành công."));
    }

    [HttpPatch("skins/{id}/status")]
    [ProducesResponseType(typeof(ApiResponse<SkinResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ToggleSkinStatus(string id, [FromBody] SkinStatusRequest? request)
    {
        var skin = await _skinRepository.GetByIdAsync(id);
        if (skin == null || string.IsNullOrEmpty(skin.Id))
        {
            return NotFound(ApiResponse<object>.Fail($"Skin với ID '{id}' không tồn tại."));
        }

        string targetStatus;
        if (!string.IsNullOrWhiteSpace(request?.Status))
        {
            targetStatus = request.Status.Trim().ToLowerInvariant();
            if (!IsValidSkinStatus(targetStatus))
            {
                return BadRequest(ApiResponse<object>.Fail(
                    "Trạng thái skin chỉ chấp nhận 'active' hoặc 'hidden'.",
                    errorCode: AuthErrorCodes.SkinInvalidStatus));
            }
        }
        else
        {
            targetStatus = string.Equals(skin.Status, "active", StringComparison.OrdinalIgnoreCase)
                ? "hidden"
                : "active";
        }

        var nextVersion = Math.Max(1, skin.Version) + 1;
        var updatedAt = DateTime.UtcNow;
        var matched = await _skinRepository.UpdateStatusAsync(skin.Id, targetStatus, updatedAt);
        if (!matched)
        {
            return NotFound(ApiResponse<object>.Fail($"Skin với ID '{id}' không tồn tại."));
        }

        skin.Status = targetStatus;
        skin.UpdatedAt = updatedAt;
        skin.Version = nextVersion;

        InvalidateActiveSkinsCache();
        InvalidateStoreStatsCache();
        await WriteAuditLogAsync(AdminAuditActions.UpdateSkinStatus, skin.Id, details: $"itemKey={skin.ItemKey}; status={targetStatus}; version={skin.Version}");

        return Ok(ApiResponse<SkinResponse>.Ok(MapToSkinResponse(skin), $"Trạng thái Skin đã chuyển sang '{skin.Status}'."));
    }

    [HttpDelete("skins/{id}")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteSkin(string id)
    {
        var skin = await _skinRepository.GetByIdAsync(id);
        if (skin == null || string.IsNullOrEmpty(skin.Id))
        {
            return NotFound(ApiResponse<object>.Fail($"Skin với ID '{id}' không tồn tại."));
        }

        if (string.Equals(skin.ItemKey, DefaultSkins.DefaultCharacterId, StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(ApiResponse<object>.Fail(
                $"Không thể xóa trang phục mặc định '{DefaultSkins.DefaultCharacterId}'.",
                errorCode: AuthErrorCodes.SkinDefaultProtected));
        }

        if (skin.SalesCount > 0)
        {
            return Conflict(ApiResponse<object>.Fail(
                $"Skin '{skin.Name}' ({skin.ItemKey}) đã có {skin.SalesCount} lượt mua. Vui lòng chuyển trạng thái sang 'hidden' thay vì xóa cứng.",
                errorCode: AuthErrorCodes.SkinHasSales));
        }

        await _skinRepository.DeleteAsync(skin.Id);
        InvalidateActiveSkinsCache();
        InvalidateStoreStatsCache();
        await WriteAuditLogAsync(AdminAuditActions.DeleteSkin, skin.Id, details: $"itemKey={skin.ItemKey}; name={skin.Name}");

        return Ok(ApiResponse<object>.Ok(null, $"Đã xóa skin '{skin.Name}' ({skin.ItemKey})."));
    }

    private void InvalidateActiveSkinsCache()
    {
        _cache?.Remove(SkinsController.ActiveSkinsCacheKey);
    }

    private void InvalidateStoreStatsCache()
    {
        _cache?.Remove(AdminStoreStatsCacheKey);
    }

    private async Task WriteAuditLogAsync(string action, string targetId, string? reason = null, string? details = null)
    {
        if (_auditLogRepository == null) return;

        await _auditLogRepository.CreateAsync(new AdminAuditLog
        {
            AdminId = User?.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system",
            AdminUsername = User?.FindFirstValue(ClaimTypes.Name) ?? "admin",
            Action = action,
            TargetUserId = targetId,
            Reason = reason,
            Details = details,
            CreatedAt = DateTime.UtcNow
        });
    }

    private static bool IsValidSkinStatus(string status) =>
        string.Equals(status, "active", StringComparison.Ordinal) ||
        string.Equals(status, "hidden", StringComparison.Ordinal);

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
        return SkinsController.MapToAdminSkinResponse(skin, owned: false);
    }
}
