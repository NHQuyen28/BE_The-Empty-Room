using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PayOS;
using PayOS.Exceptions;
using PayOS.Models.V2.PaymentRequests;
using PayOS.Models.Webhooks;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Services;

public class PayOSPaymentService : IPayOSPaymentService
{
    private readonly PayOSClient _client;
    private readonly PayOSSettings _settings;
    private readonly IPaymentRepository _paymentRepository;
    private readonly ISkinRepository _skinRepository;
    private readonly IUserRepository _userRepository;
    private readonly ILogger<PayOSPaymentService> _logger;

    public PayOSPaymentService(
        PayOSClient client,
        IOptions<PayOSSettings> settings,
        IPaymentRepository paymentRepository,
        ISkinRepository skinRepository,
        IUserRepository userRepository,
        ILogger<PayOSPaymentService> logger)
    {
        _client = client;
        _settings = settings.Value;
        _paymentRepository = paymentRepository;
        _skinRepository = skinRepository;
        _userRepository = userRepository;
        _logger = logger;
    }

    public bool IsConfigured => _settings.IsConfigured;

    public async Task<PaymentStatusResult?> GetStatusAsync(string userId, long orderCode, bool isAdmin = false)
    {
        var payment = isAdmin
            ? await _paymentRepository.GetByOrderCodeAsync(orderCode)
            : await _paymentRepository.GetByOrderCodeForUserAsync(orderCode, userId);

        if (payment is null)
            return null;

        if (PaymentStatus.IsPending(payment.Status) && IsConfigured)
        {
            try
            {
                var payOsOrder = await _client.PaymentRequests.GetAsync(orderCode);
                if (payOsOrder != null)
                {
                    var statusStr = payOsOrder.Status.ToString();
                    if (string.Equals(statusStr, "PAID", StringComparison.OrdinalIgnoreCase))
                    {
                        var marked = await _paymentRepository.MarkPaidAsync(orderCode, null);
                        if (marked)
                        {
                            await _userRepository.AddOwnedItemKeyAsync(payment.UserId, payment.ItemKey, payment.Amount);
                            await _skinRepository.IncrementSalesAsync(payment.ItemKey, payment.Amount);
                        }
                        payment.Status = PaymentStatus.Paid;
                        payment.PaidAt = DateTime.UtcNow;
                    }
                    else if (string.Equals(statusStr, "CANCELLED", StringComparison.OrdinalIgnoreCase))
                    {
                        await _paymentRepository.UpdateStatusAsync(orderCode, PaymentStatus.Cancelled);
                        payment.Status = PaymentStatus.Cancelled;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to poll PayOS API directly for order {OrderCode}.", orderCode);
            }
        }

        return new PaymentStatusResult
        {
            OrderCode = payment.OrderCode,
            Amount = payment.Amount,
            CheckoutUrl = payment.CheckoutUrl,
            QrCode = payment.QrCode,
            Status = payment.Status,
            PaidAt = payment.PaidAt
        };
    }

    public async Task<CreatePaymentLinkResponse> CreateAsync(string userId, string itemKey)
    {
        if (!IsConfigured)
            throw new InvalidOperationException("PayOS is not configured.");

        var user = await _userRepository.GetByIdAsync(userId);
        if (user is null)
            throw new KeyNotFoundException("User not found.");

        var skin = await _skinRepository.GetByKeyAsync(itemKey);
        if (skin is null || skin.Status != "active")
            throw new InvalidOperationException($"Skin '{itemKey}' is not available for purchase.");

        if (user.OwnedItemKeys != null && user.OwnedItemKeys.Contains(skin.ItemKey, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Skin '{skin.Name}' has already been purchased.");

        var orderCode = (DateTimeOffset.UtcNow.ToUnixTimeSeconds() * 1000) + RandomNumberGenerator.GetInt32(100, 999);
        while (await _paymentRepository.GetByOrderCodeAsync(orderCode) is not null)
            orderCode++;

        var description = $"{_settings.DescriptionPrefix}{RandomNumberGenerator.GetInt32(100000, 1000000)}";
        var billedAmount = (int)Math.Round(skin.Price, MidpointRounding.AwayFromZero);

        var payment = new Payment
        {
            UserId = userId,
            Username = user.Username,
            UserEmail = user.Email,
            ItemKey = skin.ItemKey,
            ItemName = skin.Name,
            OrderCode = orderCode,
            Amount = billedAmount,
            PaymentGateway = "PayOS",
            Description = description,
            CheckoutUrl = string.Empty,
            Status = PaymentStatus.Pending,
            CreatedAt = DateTime.UtcNow
        };
        await _paymentRepository.CreateAsync(payment);

        var request = new CreatePaymentLinkRequest
        {
            OrderCode = orderCode,
            Amount = billedAmount,
            Description = description,
            ReturnUrl = _settings.ReturnUrl,
            CancelUrl = _settings.CancelUrl
        };

        CreatePaymentLinkResponse response;
        try
        {
            response = await _client.PaymentRequests.CreateAsync(request);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "PayOS payment creation failed for order {OrderCode}.", orderCode);
            await _paymentRepository.UpdateStatusAsync(orderCode, PaymentStatus.Cancelled);
            throw;
        }

        await _paymentRepository.UpdateCheckoutDetailsAsync(orderCode, response.CheckoutUrl ?? string.Empty, response.PaymentLinkId, response.QrCode);

        return response;
    }

    public async Task<bool> ProcessWebhookAsync(Webhook webhook)
    {
        WebhookData data;
        try
        {
            data = await _client.Webhooks.VerifyAsync(webhook);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "PayOS webhook verification failed.");
            return false;
        }

        // Nhận diện webhook test xác thực kết nối từ PayOS Dashboard (OrderCode mặc định luôn là 123)
        if (data.OrderCode == 123 ||
            data.Description?.Contains("thử nghiệm", StringComparison.OrdinalIgnoreCase) == true ||
            data.Description?.Contains("test", StringComparison.OrdinalIgnoreCase) == true)
        {
            _logger.LogInformation("Recognized PayOS confirmation test webhook for order {OrderCode}. Returning OK for PayOS Dashboard.", data.OrderCode);
            return true;
        }

        if (!webhook.Success || !string.Equals(data.Code, "00", StringComparison.Ordinal))
        {
            var paymentForCancel = await _paymentRepository.GetByOrderCodeAsync(data.OrderCode);
            if (paymentForCancel != null && PaymentStatus.IsPending(paymentForCancel.Status))
            {
                await _paymentRepository.UpdateStatusAsync(data.OrderCode, PaymentStatus.Cancelled);
            }
            return false;
        }

        var payment = await _paymentRepository.GetByOrderCodeAsync(data.OrderCode);
        if (payment is null)
        {
            _logger.LogWarning("Webhook received for non-existent order {OrderCode}.", data.OrderCode);
            return false;
        }

        if (payment.Amount != data.Amount)
        {
            _logger.LogWarning("Webhook amount {WebhookAmount} does not match order amount {OrderAmount} for order {OrderCode}.", data.Amount, payment.Amount, data.OrderCode);
            return false;
        }

        if (PaymentStatus.IsSuccess(payment.Status))
        {
            _logger.LogInformation("Order {OrderCode} is already marked as success. Skipping redundant processing.", data.OrderCode);
            return true;
        }

        var markedPaid = await _paymentRepository.MarkPaidAsync(data.OrderCode, data.Reference);
        if (markedPaid)
        {
            await _userRepository.AddOwnedItemKeyAsync(payment.UserId, payment.ItemKey, payment.Amount);
            await _skinRepository.IncrementSalesAsync(payment.ItemKey, payment.Amount);
            _logger.LogInformation("Order {OrderCode} successfully marked as paid. Skin {ItemKey} granted to user {UserId}.", data.OrderCode, payment.ItemKey, payment.UserId);
            return true;
        }

        var reloaded = await _paymentRepository.GetByOrderCodeAsync(data.OrderCode);
        if (reloaded != null && PaymentStatus.IsSuccess(reloaded.Status))
        {
            return true;
        }

        return false;
    }
}
