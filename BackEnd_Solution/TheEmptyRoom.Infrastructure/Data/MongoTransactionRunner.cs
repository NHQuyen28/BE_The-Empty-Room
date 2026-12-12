using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Interfaces;

namespace TheEmptyRoom.Infrastructure.Data;

public class MongoTransactionRunner : IMongoTransactionRunner
{
    private readonly MongoDbContext _context;
    private readonly ILogger<MongoTransactionRunner> _logger;
    private readonly IHostEnvironment? _environment;

    private static readonly TransactionOptions DefaultTransactionOptions = new(
        readPreference: ReadPreference.Primary,
        readConcern: ReadConcern.Snapshot,
        writeConcern: WriteConcern.WMajority);

    public MongoTransactionRunner(
        MongoDbContext context,
        ILogger<MongoTransactionRunner> logger,
        IHostEnvironment? environment = null)
    {
        _context = context;
        _logger = logger;
        _environment = environment;
    }

    public async Task<T> ExecuteInTransactionAsync<T>(
        Func<IClientSessionHandle?, CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken = default)
    {
        using var session = await _context.Client.StartSessionAsync(cancellationToken: cancellationToken);
        try
        {
            return await session.WithTransactionAsync(
                async (activeSession, ct) => await operation(activeSession, ct),
                DefaultTransactionOptions,
                cancellationToken);
        }
        catch (NotSupportedException ex)
        {
            return await HandleUnsupportedTransactionAsync(operation, ex, cancellationToken);
        }
        catch (MongoCommandException ex) when (ex.Code == 20)
        {
            return await HandleUnsupportedTransactionAsync(operation, ex, cancellationToken);
        }
    }

    internal async Task<T> HandleUnsupportedTransactionAsync<T>(
        Func<IClientSessionHandle?, CancellationToken, Task<T>> operation,
        Exception ex,
        CancellationToken cancellationToken)
    {
        if (_environment?.IsProduction() == true)
        {
            _logger.LogCritical(
                ex,
                "MongoDB multi-document transactions are REQUIRED in Production. Refusing non-transactional fallback. Configure a MongoDB Replica Set / Atlas cluster.");
            throw new InvalidOperationException(
                "MongoDB multi-document transactions are required in Production (configure a Replica Set / Atlas cluster).",
                ex);
        }

        _logger.LogWarning(
            ex,
            "MongoDB deployment does not support multi-document transactions in non-Production environment. Falling back to non-transactional execution.");
        return await operation(null, cancellationToken);
    }

    public async Task ExecuteInTransactionAsync(
        Func<IClientSessionHandle?, CancellationToken, Task> operation,
        CancellationToken cancellationToken = default)
    {
        await ExecuteInTransactionAsync<bool>(async (session, ct) =>
        {
            await operation(session, ct);
            return true;
        }, cancellationToken);
    }
}
