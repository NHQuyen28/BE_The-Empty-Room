using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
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
    private readonly IPayOSPaymentService _paymentService;
    private readonly IPaymentRepository _paymentRepository;
    private readonly ILogger<PaymentsController> _logger;
    private readonly PaymentSettings _paymentSettings;

    public PaymentsController(
        IPayOSPaymentService paymentService,
        IPaymentRepository paymentRepository,
        ILogger<PaymentsController> logger,
        IOptions<PaymentSettings>? paymentSettings = null)
    {
        _paymentService = paymentService;
        _paymentRepository = paymentRepository;
        _logger = logger;
        _paymentSettings = paymentSettings?.Value ?? new PaymentSettings();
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
        var responses = items.Select(p => new PaymentResponse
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
        }).ToList();

        var paged = PagedResponse<PaymentResponse>.Create(responses, safePage, safeLimit, totalCount);
        return Ok(ApiResponse<PagedResponse<PaymentResponse>>.Ok(paged, "Payment history retrieved."));
    }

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
