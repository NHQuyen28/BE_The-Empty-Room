using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using PayOS.Exceptions;
using TheEmptyRoom.CoreAPI.DTOs.Requests;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.CoreAPI.Controllers;

[ApiController]
[Route("api/payments")]
public class PaymentsController : ControllerBase
{
    private const string DefaultPlayerCancelReason = "Người chơi chủ động hủy giao dịch trên màn hình QR.";

    private readonly IPayOSPaymentService _paymentService;
    private readonly IPaymentRepository _paymentRepository;
    private readonly ILogger<PaymentsController> _logger;
    private readonly PaymentSettings _paymentSettings;
    private readonly IMemoryCache? _cache;

    public PaymentsController(
        IPayOSPaymentService paymentService,
        IPaymentRepository paymentRepository,
        ILogger<PaymentsController> logger,
        IOptions<PaymentSettings>? paymentSettings = null,
        IMemoryCache? cache = null)
    {
        _paymentService = paymentService;
        _paymentRepository = paymentRepository;
        _logger = logger;
        _paymentSettings = paymentSettings?.Value ?? new PaymentSettings();
        _cache = cache;
    }

    [HttpGet("return")]
    [AllowAnonymous]
    [EnableCors("PayOSCallbacks")]
    public IActionResult PaymentReturn()
    {
        return PaymentCallbackPage("return");
    }

    [HttpOptions("return")]
    [AllowAnonymous]
    [EnableCors("PayOSCallbacks")]
    public IActionResult PaymentReturnOptions()
    {
        return NoContent();
    }

    [HttpPost("return")]
    [AllowAnonymous]
    [EnableCors("PayOSCallbacks")]
    public IActionResult PaymentReturnPost()
    {
        return PaymentCallbackPage("return");
    }

    /// <summary>
    /// Unauthenticated browser redirect after user cancels on PayOS UI.
    /// NEVER mutates payment status in DB (status transitions occur only via HMAC-verified PayOS webhook,
    /// PayOS API polling, background expiry worker, or authenticated Admin cancel).
    /// </summary>
    [HttpGet("cancel")]
    [AllowAnonymous]
    [EnableCors("PayOSCallbacks")]
    public IActionResult PaymentCancel([FromQuery] long? orderCode = null)
    {
        return PaymentCallbackPage("cancel");
    }

    [HttpOptions("cancel")]
    [AllowAnonymous]
    [EnableCors("PayOSCallbacks")]
    public IActionResult PaymentCancelOptions()
    {
        return NoContent();
    }

    [HttpPost("cancel")]
    [AllowAnonymous]
    [EnableCors("PayOSCallbacks")]
    public IActionResult PaymentCancelPost([FromQuery] long? orderCode = null)
    {
        return PaymentCallbackPage("cancel");
    }

    private ContentResult PaymentCallbackPage(string callback)
    {
        var targetOrigin = !string.IsNullOrWhiteSpace(_paymentSettings.FrontendOrigin)
            ? _paymentSettings.FrontendOrigin.Trim()
            : "*";
        var messageJson = JsonSerializer.Serialize(new { unityPayment = callback });
        var originJson = JsonSerializer.Serialize(targetOrigin);
        var html = $"<!doctype html><html><body><script>window.parent.postMessage({messageJson}, {originJson});</script></body></html>";
        return Content(html, "text/html");
    }

    [HttpGet("me")]
    [Authorize]
    [ProducesResponseType(typeof(ApiResponse<PagedResponse<PaymentResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetMyPayments(
        [FromQuery] int page = 1,
        [FromQuery] int limit = 10)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
            return Unauthorized(ApiResponse<object>.Fail("User identity is missing."));

        var safePage = page < 1 ? 1 : page;
        var safeLimit = limit < 1 ? 10 : Math.Min(limit, 100);

        var (items, totalCount) = await _paymentRepository.GetByUserIdPagedAsync(userId, safePage, safeLimit);
        var responses = items.Select(MapToPaymentResponse).ToList();

        var paged = PagedResponse<PaymentResponse>.Create(responses, safePage, safeLimit, totalCount);
        return Ok(ApiResponse<PagedResponse<PaymentResponse>>.Ok(paged, "Payment history retrieved."));
    }

    /// <summary>
    /// Allows the authenticated owner of a pending order to cancel it explicitly (e.g. from QR modal).
    /// Performs an atomic pending -> cancel transition in MongoDB, cancels the PayOS link best-effort,
    /// and invalidates admin stats caches without touching anonymous PayOS callback routes.
    /// </summary>
    [HttpPost("{orderCode:long}/cancel")]
    [Authorize]
    [EnableRateLimiting("payment-limiter")]
    [ProducesResponseType(typeof(ApiResponse<PaymentResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CancelMyOrder(
        long orderCode,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] CancelMyOrderRequest? request = null)
    {
        var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (string.IsNullOrWhiteSpace(currentUserId))
            return Unauthorized(ApiResponse<object>.Fail("User identity is missing."));

        var cancelReason = NormalizePlayerCancelReason(request?.Reason);

        try
        {
            var existingOrder = await _paymentRepository.GetByOrderCodeAsync(orderCode);
            if (existingOrder is null || !string.Equals(existingOrder.UserId, currentUserId, StringComparison.Ordinal))
            {
                return NotFound(ApiResponse<object>.Fail($"Không tìm thấy đơn hàng #{orderCode}."));
            }

            if (!PaymentStatus.IsPending(existingOrder.Status))
            {
                return Conflict(ApiResponse<object>.Fail(
                    $"Đơn hàng #{orderCode} đang ở trạng thái '{existingOrder.Status}' và không thể hủy.",
                    errorCode: AuthErrorCodes.OrderAlreadyTerminal));
            }

            // Atomic CAS (pending & not past due -> cancel) prevents race with PayOS webhook or expiry worker.
            var cancelled = await _paymentRepository.CancelOrderAsync(orderCode.ToString(), cancelReason);
            if (!cancelled)
            {
                var reloaded = await _paymentRepository.GetByOrderCodeAsync(orderCode);
                var currentStatus = reloaded?.Status ?? existingOrder.Status;
                return Conflict(ApiResponse<object>.Fail(
                    $"Đơn hàng #{orderCode} đang ở trạng thái '{currentStatus}' và không thể hủy.",
                    errorCode: AuthErrorCodes.OrderAlreadyTerminal));
            }

            _cache?.Remove(StoreCacheKeys.AdminStoreStats);
            _cache?.Remove(StoreCacheKeys.AdminDashboardKpis);

            // Best-effort cancellation on PayOS gateway (never fails the 200 OK once DB transitioned to cancel).
            if (_paymentService.IsConfigured)
            {
                try
                {
                    await _paymentService.CancelPayOSLinkAsync(orderCode, cancelReason);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(
                        ex,
                        "Best-effort PayOS link cancellation failed for order {OrderCode} after player cancel.",
                        orderCode);
                }
            }

            var updatedOrder = await _paymentRepository.GetByOrderCodeAsync(orderCode);
            if (updatedOrder is null)
            {
                existingOrder.Status = PaymentStatus.Cancelled;
                existingOrder.Note = cancelReason;
                updatedOrder = existingOrder;
            }

            return Ok(ApiResponse<PaymentResponse>.Ok(
                MapToPaymentResponse(updatedOrder),
                $"Đơn hàng #{orderCode} đã được hủy thành công."));
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Unexpected error in CancelMyOrder for order {OrderCode}, user {UserId}. TraceId={TraceId}",
                orderCode,
                currentUserId,
                HttpContext.TraceIdentifier);

            return StatusCode(
                StatusCodes.Status500InternalServerError,
                ApiResponse<object>.Fail(
                    "An unexpected error occurred while cancelling the order.",
                    errorCode: AuthErrorCodes.InternalServerError,
                    traceId: HttpContext.TraceIdentifier));
        }
    }

    private static string NormalizePlayerCancelReason(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return DefaultPlayerCancelReason;

        var trimmed = reason.Trim();
        if (trimmed.Contains("Người chơi", StringComparison.OrdinalIgnoreCase))
            return trimmed;

        return $"Người chơi chủ động hủy: {trimmed}";
    }

    private static PaymentResponse MapToPaymentResponse(Payment p) => new()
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
        QrCode = p.QrCode,
        Status = p.Status,
        TransactionRef = p.TransactionRef,
        CreatedAt = p.CreatedAt,
        ExpiryTime = p.ExpiryTime ?? p.GetEffectiveExpiryTime(),
        PaidAt = p.PaidAt,
        Note = p.Note
    };

    [HttpGet("{orderCode:long}/status")]
    [HttpGet("/api/payment/order/{orderCode:long}")]
    [Authorize]
    public async Task<IActionResult> GetStatus(long orderCode)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
            return Unauthorized(ApiResponse<object>.Fail("User identity is missing."));

        try
        {
            var isAdmin = User.IsInRole("admin") || User.IsInRole("ADMIN");
            var payment = await _paymentService.GetStatusAsync(userId, orderCode, isAdmin);
            if (payment is null)
                return NotFound(ApiResponse<object>.Fail("Payment not found."));

            return Ok(ApiResponse<PaymentResponse>.Ok(new PaymentResponse
            {
                OrderCode = payment.OrderCode,
                Amount = payment.Amount,
                CheckoutUrl = payment.CheckoutUrl,
                QrCode = payment.QrCode,
                Status = payment.Status,
                CreatedAt = payment.CreatedAt,
                ExpiryTime = payment.ExpiryTime,
                PaidAt = payment.PaidAt,
                Note = payment.Note
            }, "Payment status retrieved."));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error in GetStatus for order {OrderCode}.", orderCode);
            return StatusCode(StatusCodes.Status500InternalServerError,
                ApiResponse<object>.Fail("An unexpected error occurred while retrieving payment status.", errorCode: AuthErrorCodes.InternalServerError, traceId: HttpContext.TraceIdentifier));
        }
    }

    [HttpPost("checkout")]
    [HttpPost("/api/payment/payos/create-link")]
    [Authorize]
    public async Task<IActionResult> CreateCheckout([FromBody] CreateCheckoutRequest request)
    {
        if (!_paymentService.IsConfigured)
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                ApiResponse<object>.Fail("PayOS is not configured."));

        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
            return Unauthorized(ApiResponse<object>.Fail("User identity is missing."));

        try
        {
            var payment = await _paymentService.CreateAsync(
                userId,
                request.ItemKey,
                request.Amount,
                request.ExpectedUpdatedAt,
                request.ExpectedVersion);
            var createdAt = DateTime.UtcNow;
            var expiryTime = payment.ExpiredAt.HasValue
                ? DateTimeOffset.FromUnixTimeSeconds(payment.ExpiredAt.Value).UtcDateTime
                : createdAt.Add(_paymentSettings.GetPendingDuration());

            return Ok(ApiResponse<PaymentResponse>.Ok(new PaymentResponse
            {
                OrderCode = payment.OrderCode,
                Amount = payment.Amount,
                CheckoutUrl = payment.CheckoutUrl ?? string.Empty,
                QrCode = payment.QrCode,
                Bin = payment.Bin,
                AccountNumber = payment.AccountNumber,
                AccountName = payment.AccountName,
                Description = payment.Description,
                Status = PaymentStatus.Pending,
                CreatedAt = createdAt,
                ExpiryTime = expiryTime
            }, "PayOS checkout created."));
        }
        catch (PendingPaymentExistsException ex)
        {
            return Conflict(new ApiResponse<object>
            {
                Success = false,
                Message = ex.Message,
                Errors = new List<string> { ex.Message },
                ErrorCode = AuthErrorCodes.PaymentPendingExists,
                Data = new
                {
                    orderCode = ex.ExistingOrderCode,
                    checkoutUrl = ex.CheckoutUrl,
                    expiryTime = ex.ExpiryTime
                }
            });
        }
        catch (ArgumentOutOfRangeException ex)
        {
            return BadRequest(ApiResponse<object>.Fail(ex.Message, errorCode: AuthErrorCodes.SkinInvalidPrice));
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ApiResponse<object>.Fail(ex.Message));
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(ApiResponse<object>.Fail(ex.Message));
        }
        catch (ApiException ex)
        {
            _logger.LogError(ex, "PayOS checkout API error for user {UserId}, item {ItemKey}.", userId, request.ItemKey);
            return StatusCode(StatusCodes.Status502BadGateway,
                ApiResponse<object>.Fail("Không thể khởi tạo liên kết thanh toán PayOS. Vui lòng thử lại sau.", traceId: HttpContext.TraceIdentifier));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error in CreateCheckout.");
            return StatusCode(StatusCodes.Status500InternalServerError,
                ApiResponse<object>.Fail("An unexpected error occurred while creating checkout.", errorCode: AuthErrorCodes.InternalServerError, traceId: HttpContext.TraceIdentifier));
        }
    }
}
