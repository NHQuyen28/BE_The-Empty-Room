using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PayOS.Exceptions;
using TheEmptyRoom.CoreAPI.DTOs.Requests;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.Infrastructure.Interfaces;

namespace TheEmptyRoom.CoreAPI.Controllers;

[ApiController]
[Route("api/payments")]
public class PaymentsController : ControllerBase
{
    private readonly IPayOSPaymentService _paymentService;

    public PaymentsController(IPayOSPaymentService paymentService) => _paymentService = paymentService;

    [HttpGet("return")]
    [AllowAnonymous]
    public IActionResult PaymentReturn()
    {
        return PaymentCallbackPage("return");
    }

    [HttpOptions("return")]
    [AllowAnonymous]
    public IActionResult PaymentReturnOptions()
    {
        return NoContent();
    }

    [HttpPost("return")]
    [AllowAnonymous]
    public IActionResult PaymentReturnPost()
    {
        return PaymentCallbackPage("return");
    }

    private ContentResult PaymentCallbackPage(string callback)
    {
        var message = $"{{\"unityPayment\":\"{callback}\"}}";
        var html = $"<!doctype html><html><body><script>window.parent.postMessage({message}, '*');</script></body></html>";
        return Content(html, "text/html");
    }

    [HttpGet("{orderCode:long}/status")]
    [Authorize]
    public async Task<IActionResult> GetStatus(long orderCode)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
            return Unauthorized(ApiResponse<object>.Fail("User identity is missing."));

        var payment = await _paymentService.GetStatusAsync(userId, orderCode);
        if (payment is null)
            return NotFound(ApiResponse<object>.Fail("Payment not found."));

        return Ok(ApiResponse<PaymentResponse>.Ok(new PaymentResponse
        {
            OrderCode = payment.OrderCode,
            Amount = payment.Amount,
            CheckoutUrl = payment.CheckoutUrl,
            Status = payment.Status,
            PaidAt = payment.PaidAt
        }, "Payment status retrieved."));
    }

    [HttpPost("checkout")]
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
            var payment = await _paymentService.CreateAsync(userId, request.ItemKey);
            return Ok(ApiResponse<PaymentResponse>.Ok(new PaymentResponse
            {
                OrderCode = payment.OrderCode,
                Amount = payment.Amount,
                CheckoutUrl = payment.CheckoutUrl ?? string.Empty,
                Status = "Pending"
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
    }
}