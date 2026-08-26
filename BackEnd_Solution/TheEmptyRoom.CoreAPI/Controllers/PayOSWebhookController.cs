using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PayOS.Models.Webhooks;
using TheEmptyRoom.Infrastructure.Interfaces;

namespace TheEmptyRoom.CoreAPI.Controllers;

[ApiController]
[AllowAnonymous]
[Route("api/webhooks/payos")]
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
            await _paymentService.ProcessWebhookAsync(webhook);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "PayOS webhook processing failed.");
        }

        return Ok();
    }
}