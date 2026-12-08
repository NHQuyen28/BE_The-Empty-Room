using Microsoft.Extensions.Logging;
using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Interfaces;

namespace TheEmptyRoom.Infrastructure.Data;

public class MongoTransactionRunner : IMongoTransactionRunner
{
    private readonly MongoDbContext _context;
    private readonly ILogger<MongoTransactionRunner> _logger;

    private static readonly TransactionOptions DefaultTransactionOptions = new(
        readPreference: ReadPreference.Primary,
        readConcern: ReadConcern.Snapshot,
        writeConcern: WriteConcern.WMajority);

    public MongoTransactionRunner(MongoDbContext context, ILogger<MongoTransactionRunner> logger)
    {
        _context = context;
        _logger = logger;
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
            _logger.LogWarning(
                ex,
                "MongoDB deployment does not support multi-document transactions (standalone server detected). Configure a replica set (e.g. MongoDB Atlas) for full ACID guarantees.");
            return await operation(null, cancellationToken);
        }
        catch (MongoCommandException ex) when (ex.Code == 20)
        {
            _logger.LogWarning(
                ex,
                "MongoDB rejected transaction (error code 20: IllegalOperation — requires replica set or sharded cluster). Falling back to non-transactional execution.");
            return await operation(null, cancellationToken);
        }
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
