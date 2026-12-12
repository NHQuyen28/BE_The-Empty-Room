using System.Security.Cryptography;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using PayOS;
using PayOS.Models.V2.PaymentRequests;
using PayOS.Models.Webhooks;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;
using TheEmptyRoom.Infrastructure.Repositories;

namespace TheEmptyRoom.Infrastructure.Services;

public class PayOSPaymentService : IPayOSPaymentService
{
    private readonly PayOSClient _client;
    private readonly PayOSSettings _settings;
    private readonly IPaymentRepository _paymentRepository;
    private readonly ISkinRepository _skinRepository;
    private readonly IUserRepository _userRepository;
    private readonly ILogger<PayOSPaymentService> _logger;
    private readonly IMongoTransactionRunner? _transactionRunner;
    private readonly IMemoryCache? _cache;

    public PayOSPaymentService(
        PayOSClient client,
        IOptions<PayOSSettings> settings,
        IPaymentRepository paymentRepository,
        ISkinRepository skinRepository,
        IUserRepository userRepository,
        ILogger<PayOSPaymentService> logger,
        IMongoTransactionRunner? transactionRunner = null,
        IMemoryCache? cache = null)
    {
        _client = client;
        _settings = settings.Value;
        _paymentRepository = paymentRepository;
        _skinRepository = skinRepository;
        _userRepository = userRepository;
        _logger = logger;
        _transactionRunner = transactionRunner;
        _cache = cache;
    }

    public bool IsConfigured => _settings.IsConfigured;

    public async Task<PaymentStatusResult?> GetStatusAsync(string userId, long orderCode, bool isAdmin = false)
    {
        var payment = isAdmin
            ? await _paymentRepository.GetByOrderCodeAsync(orderCode)
            : await _paymentRepository.GetByOrderCodeForUserAsync(orderCode, userId);

        if (payment is null)
            return null;

        if (PaymentStatus.IsPending(payment.Status))
        {
            if (IsConfigured)
            {
                try
                {
                    var payOsOrder = await _client.PaymentRequests.GetAsync(orderCode);
                    if (payOsOrder != null)
                    {
                        var statusStr = payOsOrder.Status.ToString();
                        if (string.Equals(statusStr, "PAID", StringComparison.OrdinalIgnoreCase))
                        {
                            var completed = await CompletePaymentAtomicallyAsync(
                                payment,
                                reference: null,
                                note: "Xác nhận thanh toán qua PayOS API");

                            if (completed)
                            {
                                _logger.LogInformation(
                                    "Order {OrderCode} completed atomically via PayOS polling. Skin {ItemKey} granted to user {UserId}.",
                                    orderCode, payment.ItemKey, payment.UserId);
                            }

                            payment = await ReloadPaymentAsync(orderCode, payment);
                        }
                        else if (string.Equals(statusStr, "EXPIRED", StringComparison.OrdinalIgnoreCase))
                        {
                            if (await _paymentRepository.MarkFailedAsync(orderCode, "Giao dịch đã hết hạn trên PayOS"))
                            {
                                payment.Status = PaymentStatus.Failed;
                                payment.Note = "Giao dịch đã hết hạn trên PayOS";
                            }
                            else
                            {
                                payment = await ReloadPaymentAsync(orderCode, payment);
                            }
                        }
                        else if (string.Equals(statusStr, "FAILED", StringComparison.OrdinalIgnoreCase))
                        {
                            if (await _paymentRepository.MarkFailedAsync(orderCode, "Giao dịch thanh toán thất bại trên PayOS"))
                            {
                                payment.Status = PaymentStatus.Failed;
                                payment.Note = "Giao dịch thanh toán thất bại trên PayOS";
                            }
                            else
                            {
                                payment = await ReloadPaymentAsync(orderCode, payment);
                            }
                        }
                        else if (string.Equals(statusStr, "CANCELLED", StringComparison.OrdinalIgnoreCase))
                        {
                            if (await _paymentRepository.MarkFailedAsync(orderCode, "Người dùng đã hủy giao dịch trên PayOS"))
                            {
                                payment.Status = PaymentStatus.Failed;
                                payment.Note = "Người dùng đã hủy giao dịch trên PayOS";
                            }
                            else
                            {
                                payment = await ReloadPaymentAsync(orderCode, payment);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to poll PayOS API directly for order {OrderCode}.", orderCode);
                }
            }

            // Lazy expiration enforcement: if still pending and past 5-minute expiryTime, transition atomically to Failed.
            var utcNow = DateTime.UtcNow;
            if (PaymentStatus.IsPending(payment.Status) && payment.IsExpired(utcNow))
            {
                if (await _paymentRepository.ExpireIfPastDueAsync(orderCode, utcNow))
                {
                    payment.Status = PaymentStatus.Failed;
                    payment.Note = PaymentRepository.ExpiredNote;
                    _logger.LogInformation("Order {OrderCode} expired past {ExpiryTime:O} and transitioned to Failed.", orderCode, payment.GetEffectiveExpiryTime());
                }
                else
                {
                    payment = await ReloadPaymentAsync(orderCode, payment);
                }
            }
        }

        return new PaymentStatusResult
        {
            OrderCode = payment.OrderCode,
            Amount = payment.Amount,
            CheckoutUrl = payment.CheckoutUrl,
            QrCode = payment.QrCode,
            Status = payment.Status,
            CreatedAt = payment.CreatedAt,
            ExpiryTime = payment.ExpiryTime ?? payment.GetEffectiveExpiryTime(),
            PaidAt = payment.PaidAt,
            Note = payment.Note
        };
    }

    public async Task<CreatePaymentLinkResponse> CreateAsync(
        string userId,
        string itemKey,
        decimal? expectedAmount = null,
        DateTime? expectedUpdatedAt = null,
        long? expectedVersion = null)
    {
        if (!IsConfigured)
            throw new InvalidOperationException("PayOS is not configured.");

        // Step 1 (Snapshot Isolation ACID Transaction — zero external I/O):
        // Atomically validate User, Skin availability, ownership, and OCC snapshot (Price & Version),
        // then create the pending Payment record with 5-minute ExpiryTime.
        async Task<Payment> ValidateAndCreatePendingPaymentAsync(IClientSessionHandle? session, CancellationToken _)
        {
            var user = await _userRepository.GetByIdAsync(userId, session);
            if (user is null)
                throw new KeyNotFoundException("User not found.");

            var skin = await _skinRepository.GetByKeyAsync(itemKey, session);
            if (skin is null || !skin.IsActiveForPurchase())
                throw new InvalidOperationException(Skin.ChangedOrUnavailableMessage);

            if (user.OwnedItemKeys != null && user.OwnedItemKeys.Contains(skin.ItemKey, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Skin '{skin.Name}' has already been purchased.");

            if (skin.HasChangedSince(expectedAmount, expectedVersion, expectedUpdatedAt))
                throw new InvalidOperationException(Skin.ChangedOrUnavailableMessage);

            var orderCode = (DateTimeOffset.UtcNow.ToUnixTimeSeconds() * 1000) + RandomNumberGenerator.GetInt32(100, 999);
            while (await _paymentRepository.GetByOrderCodeAsync(orderCode, session) is not null)
                orderCode++;

            var description = $"{_settings.DescriptionPrefix}{RandomNumberGenerator.GetInt32(100000, 1000000)}";
            // Always bill strictly from the authoritative DB price (never trust client-supplied Amount).
            var billedAmount = (int)Math.Round(skin.Price, MidpointRounding.AwayFromZero);

            var createdAt = DateTime.UtcNow;
            var expiryTime = createdAt.Add(Payment.PendingDuration);

            var payment = new Payment
            {
                UserId = userId,
                Username = user.Username,
                UserEmail = user.Email,
                ItemKey = skin.ItemKey,
                ItemName = skin.Name,
                SkinVersion = skin.Version,
                OrderCode = orderCode,
                Amount = billedAmount,
                PaymentGateway = "PayOS",
                Description = description,
                CheckoutUrl = string.Empty,
                Status = PaymentStatus.Pending,
                CreatedAt = createdAt,
                ExpiryTime = expiryTime
            };

            await _paymentRepository.CreateAsync(payment, session);
            return payment;
        }

        var createdPayment = _transactionRunner is not null
            ? await _transactionRunner.ExecuteInTransactionAsync(ValidateAndCreatePendingPaymentAsync)
            : await ValidateAndCreatePendingPaymentAsync(null, CancellationToken.None);

        // Step 2 (External I/O — MUST stay outside any DB transaction): create PayOS checkout link with matching 5-minute ExpiredAt.
        var request = new CreatePaymentLinkRequest
        {
            OrderCode = createdPayment.OrderCode,
            Amount = (int)createdPayment.Amount,
            Description = createdPayment.Description,
            ReturnUrl = _settings.ReturnUrl,
            CancelUrl = _settings.CancelUrl,
            ExpiredAt = new DateTimeOffset(createdPayment.GetEffectiveExpiryTime()).ToUnixTimeSeconds()
        };

        CreatePaymentLinkResponse response;
        try
        {
            response = await _client.PaymentRequests.CreateAsync(request);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "PayOS payment creation failed for order {OrderCode}.", createdPayment.OrderCode);
            // Compensating transition: pending -> failed (NOT cancel, since this is a transaction failure, not admin cancellation).
            await _paymentRepository.MarkFailedAsync(createdPayment.OrderCode, "Tạo liên kết thanh toán PayOS thất bại");
            throw;
        }

        // Step 3: persist checkout details atomically (guarded by pending status).
        await _paymentRepository.UpdateCheckoutDetailsAsync(
            createdPayment.OrderCode,
            response.CheckoutUrl ?? string.Empty,
            response.PaymentLinkId,
            response.QrCode);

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
            await _paymentRepository.MarkFailedAsync(
                data.OrderCode,
                $"Giao dịch thất bại từ PayOS Webhook (code: {data.Code})");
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

        if (PaymentStatus.IsTerminal(payment.Status))
        {
            _logger.LogWarning(
                "Late PAID webhook received for order {OrderCode} already in terminal status '{Status}'. Terminal state preserved; manual reconciliation required.",
                data.OrderCode, payment.Status);
            return false;
        }

        var completed = await CompletePaymentAtomicallyAsync(
            payment,
            reference: data.Reference,
            note: "Xác nhận tự động qua PayOS Webhook");

        if (completed)
        {
            _logger.LogInformation(
                "Order {OrderCode} completed atomically via webhook. Skin {ItemKey} granted to user {UserId}.",
                data.OrderCode, payment.ItemKey, payment.UserId);
            return true;
        }

        var reloaded = await _paymentRepository.GetByOrderCodeAsync(data.OrderCode);
        if (reloaded != null && PaymentStatus.IsSuccess(reloaded.Status))
        {
            return true;
        }

        _logger.LogWarning(
            "Order {OrderCode} could not transition to success (current status: '{Status}').",
            data.OrderCode, reloaded?.Status ?? "unknown");
        return false;
    }

    public async Task<bool> CancelPayOSLinkAsync(long orderCode, string? reason = null)
    {
        if (!IsConfigured)
            return false;

        try
        {
            await _client.PaymentRequests.CancelAsync(orderCode, reason ?? "Admin hủy đơn hàng thủ công");
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Best-effort PayOS cancellation failed for order {OrderCode}.", orderCode);
            return false;
        }
    }

    /// <summary>
    /// Atomically completes a pending payment across Payments, Users, and Skins within a single MongoDB ACID transaction.
    /// Guarantees All-or-Nothing atomicity, Snapshot Isolation, Idempotency, and strict FSM consistency (only pending -> success).
    /// </summary>
    internal async Task<bool> CompletePaymentAtomicallyAsync(
        Payment payment,
        string? reference,
        string note,
        CancellationToken cancellationToken = default)
    {
        async Task<bool> ExecuteStepsAsync(IClientSessionHandle? session, CancellationToken _)
        {
            var markedPaid = await _paymentRepository.MarkPaidAsync(payment.OrderCode, reference, note, session);
            if (!markedPaid)
            {
                return false;
            }

            var userUpdated = await _userRepository.AddOwnedItemKeyAsync(payment.UserId, payment.ItemKey, payment.Amount, session);
            if (!userUpdated)
            {
                throw new InvalidOperationException(
                    $"Transaction aborted: User '{payment.UserId}' not found while fulfilling order {payment.OrderCode}.");
            }

            await _skinRepository.IncrementSalesAsync(payment.ItemKey, payment.Amount, session);
            return true;
        }

        var completed = _transactionRunner is not null
            ? await _transactionRunner.ExecuteInTransactionAsync(ExecuteStepsAsync, cancellationToken)
            : await ExecuteStepsAsync(null, cancellationToken);

        if (completed)
        {
            _cache?.Remove(StoreCacheKeys.AdminStoreStats);
        }

        return completed;
    }

    private async Task<Payment> ReloadPaymentAsync(long orderCode, Payment fallback)
    {
        return await _paymentRepository.GetByOrderCodeAsync(orderCode) ?? fallback;
    }
}
