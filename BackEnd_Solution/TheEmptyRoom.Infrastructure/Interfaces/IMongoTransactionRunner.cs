using MongoDB.Driver;

namespace TheEmptyRoom.Infrastructure.Interfaces;

/// <summary>
/// Runs multi-document MongoDB operations inside an ACID transaction
/// (Snapshot Isolation, Majority WriteConcern, Primary ReadPreference, automatic TransientTransactionError retry).
/// Callbacks MUST be idempotent and MUST NOT perform external network/HTTP I/O.
/// </summary>
public interface IMongoTransactionRunner
{
    Task<T> ExecuteInTransactionAsync<T>(
        Func<IClientSessionHandle?, CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken = default);

    Task ExecuteInTransactionAsync(
        Func<IClientSessionHandle?, CancellationToken, Task> operation,
        CancellationToken cancellationToken = default);
}
