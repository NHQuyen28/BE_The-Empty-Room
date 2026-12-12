using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Interfaces;

namespace TheEmptyRoom.Infrastructure.Services;

/// <summary>
/// Periodically sweeps pending payments whose ExpiryTime has elapsed
/// and atomically transitions them from "pending" to "failed".
/// </summary>
public class PaymentExpiryBackgroundService : BackgroundService
{
    public static readonly TimeSpan DefaultSweepInterval = TimeSpan.FromSeconds(15);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<PaymentExpiryBackgroundService> _logger;
    private readonly TimeSpan _sweepInterval;

    public PaymentExpiryBackgroundService(
        IServiceScopeFactory scopeFactory,
        ILogger<PaymentExpiryBackgroundService> logger,
        IOptions<PaymentSettings>? paymentSettings = null)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _sweepInterval = paymentSettings?.Value.GetSweepInterval() ?? DefaultSweepInterval;
    }

    public TimeSpan EffectiveSweepInterval => _sweepInterval;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await SweepOnceAsync(stoppingToken);

        using var timer = new PeriodicTimer(_sweepInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await SweepOnceAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Graceful shutdown
        }
    }

    internal async Task<long> SweepOnceAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var paymentRepository = scope.ServiceProvider.GetRequiredService<IPaymentRepository>();
            var expiredCount = await paymentRepository.ExpirePendingPaymentsAsync(DateTime.UtcNow, cancellationToken);

            if (expiredCount > 0)
            {
                _logger.LogInformation(
                    "PaymentExpiryBackgroundService transitioned {Count} expired pending payment(s) to Failed.",
                    expiredCount);
            }

            return expiredCount;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return 0;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "PaymentExpiryBackgroundService encountered an error while expiring pending payments.");
            return 0;
        }
    }
}
