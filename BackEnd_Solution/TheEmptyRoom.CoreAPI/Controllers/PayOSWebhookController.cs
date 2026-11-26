using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using PayOS.Models.Webhooks;
using TheEmptyRoom.Infrastructure.Interfaces;

namespace TheEmptyRoom.CoreAPI.Controllers;

[ApiController]
[AllowAnonymous]
[EnableCors("PayOSCallbacks")]
[Route("api/payment/payos/webhook")]
[Route("api/webhooks/payos")]
[Route("api/payments/payos-webhook")]
public class PayOSWebhookController : ControllerBase
{
    private readonly IPayOSPaymentService _paymentService;
    private readonly ILogger<PayOSWebhookController> _logger;

    public PayOSWebhookController(IPayOSPaymentService paymentService, ILogger<PayOSWebhookController> logger)
    {
        _paymentService = paymentService;
        _logger = logger;
    }

    [HttpPost]
    public async Task<IActionResult> Receive([FromBody] Webhook webhook)
    {
        try
        {
            var success = await _paymentService.ProcessWebhookAsync(webhook);
            if (!success)
            {
                _logger.LogWarning("PayOS webhook verification or processing failed for order {OrderCode}.", webhook?.Data?.OrderCode);
                return BadRequest(new { success = false, message = "Webhook verification failed or order invalid." });
            }

            return Ok(new { success = true, message = "Webhook processed successfully." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "PayOS webhook processing failed.");
            return StatusCode(StatusCodes.Status500InternalServerError,
                new { success = false, message = "An unexpected error occurred while processing webhook." });
        }
    }
}