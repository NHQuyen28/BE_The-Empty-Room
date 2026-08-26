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
    private readonly IPaidItemRepository _paidItemRepository;
    private readonly IUserPaidItemRepository _userPaidItemRepository;
    private readonly IUserRepository _userRepository;
    private readonly ILogger<PayOSPaymentService> _logger;

    public PayOSPaymentService(
        PayOSClient client,
        IOptions<PayOSSettings> settings,
        IPaymentRepository paymentRepository,
        IPaidItemRepository paidItemRepository,
        IUserPaidItemRepository userPaidItemRepository,
        IUserRepository userRepository,
        ILogger<PayOSPaymentService> logger)
    {
        _client = client;
        _settings = settings.Value;
        _paymentRepository = paymentRepository;
        _paidItemRepository = paidItemRepository;
        _userPaidItemRepository = userPaidItemRepository;
        _userRepository = userRepository;
        _logger = logger;
    }

    public bool IsConfigured => _settings.IsConfigured;

    public async Task<PaymentStatusResult?> GetStatusAsync(string userId, long orderCode)
    {
        var payment = await _paymentRepository.GetByOrderCodeForUserAsync(orderCode, userId);
        if (payment is null)
            return null;

        return new PaymentStatusResult
        {
            OrderCode = payment.OrderCode,
            Amount = payment.Amount,
            CheckoutUrl = payment.CheckoutUrl,
            Status = payment.Status,
            PaidAt = payment.PaidAt
        };
    }

    public async Task<CreatePaymentLinkResponse> CreateAsync(string userId, string itemKey)
    {
        if (!IsConfigured)
            throw new InvalidOperationException("PayOS is not configured.");

        if (await _userRepository.GetByIdAsync(userId) is null)
            throw new KeyNotFoundException("User not found.");

        var item = await _paidItemRepository.GetActiveByKeyAsync(itemKey);
        if (item is null)
            throw new InvalidOperationException("Premium item is not configured.");

        if (await _userPaidItemRepository.ExistsAsync(userId, item.Id!))
            throw new InvalidOperationException("Premium item has already been purchased.");

        var orderCode = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        while (await _paymentRepository.GetByOrderCodeAsync(orderCode) is not null)
            orderCode++;

        var description = $"{_settings.DescriptionPrefix}{RandomNumberGenerator.GetInt32(100000, 1000000)}";
        var request = new CreatePaymentLinkRequest
        {
            OrderCode = orderCode,
            Amount = (int)Math.Round(item.Price, MidpointRounding.AwayFromZero),
            Description = description,
            ReturnUrl = _settings.ReturnUrl,
            CancelUrl = _settings.CancelUrl
        };

        CreatePaymentLinkResponse response;
        try
        {
            response = await _client.PaymentRequests.CreateAsync(request);
        }
        catch (ApiException ex)
        {
            _logger.LogError(ex, "PayOS payment creation failed for order {OrderCode}.", orderCode);
            throw;
        }

        await _paymentRepository.CreateAsync(new Payment
        {
            UserId = userId,
            PaidItemId = item.Id!,
            OrderCode = orderCode,
            Amount = item.Price,
            Description = description,
            CheckoutUrl = response.CheckoutUrl ?? string.Empty,
            PaymentLinkId = response.PaymentLinkId
        });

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

        if (!webhook.Success && !string.Equals(data.Code, "00", StringComparison.Ordinal))
            return false;

        var payment = await _paymentRepository.GetByOrderCodeAsync(data.OrderCode);
        if (payment is null || payment.Amount != data.Amount)
            return false;

        if (payment.Status == PaymentStatus.Paid)
            return true;

        var markedPaid = await _paymentRepository.MarkPaidAsync(data.OrderCode, data.Reference);
        if (!markedPaid)
            return false;

        return await _userPaidItemRepository.GrantAsync(
            payment.UserId,
            payment.PaidItemId,
            data.OrderCode);
    }
}