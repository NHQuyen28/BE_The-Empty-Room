using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using PayOS.Exceptions;
using TheEmptyRoom.CoreAPI.DTOs.Requests;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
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

    public PaymentsController(
        IPayOSPaymentService paymentService,
        IPaymentRepository paymentRepository,
        ILogger<PaymentsController> logger)
    {
        _paymentService = paymentService;
        _paymentRepository = paymentRepository;
        _logger = logger;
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

    [HttpGet("cancel")]
    [AllowAnonymous]
    [EnableCors("PayOSCallbacks")]
    public async Task<IActionResult> PaymentCancel([FromQuery] long? orderCode)
    {
        if (orderCode.HasValue)
        {
            await _paymentRepository.MarkFailedAsync(
                orderCode.Value,
                "Người dùng hủy giao dịch trên cổng thanh toán PayOS");
        }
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
    public async Task<IActionResult> PaymentCancelPost([FromQuery] long? orderCode)
    {
        if (orderCode.HasValue)
        {
            await _paymentRepository.MarkFailedAsync(
                orderCode.Value,
                "Người dùng hủy giao dịch trên cổng thanh toán PayOS");
        }
        return PaymentCallbackPage("cancel");
    }

    private ContentResult PaymentCallbackPage(string callback)
    {
        var message = $"{{\"unityPayment\":\"{callback}\"}}";
        var html = $"<!doctype html><html><body><script>window.parent.postMessage({message}, '*');</script></body></html>";
        return Content(html, "text/html");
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
            var isAdmin = User.IsInRole("admin");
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
                ApiResponse<object>.Fail("An unexpected error occurred while retrieving payment status."));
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
                : createdAt.Add(Payment.PendingDuration);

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
            return StatusCode(StatusCodes.Status502BadGateway,
                ApiResponse<object>.Fail($"PayOS checkout failed: {ex.Message}"));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error in CreateCheckout.");
            return StatusCode(StatusCodes.Status500InternalServerError,
                ApiResponse<object>.Fail("An unexpected error occurred while creating checkout."));
        }
    }
}
