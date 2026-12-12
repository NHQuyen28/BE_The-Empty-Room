using MongoDB.Bson;
using TheEmptyRoom.Infrastructure.Data;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface IDatabaseHealthChecker
{
    Task<bool> PingAsync(CancellationToken cancellationToken = default);
}

public class MongoDatabaseHealthChecker : IDatabaseHealthChecker
{
    private readonly MongoDbContext _context;

    public MongoDatabaseHealthChecker(MongoDbContext context)
    {
        _context = context;
    }

    public async Task<bool> PingAsync(CancellationToken cancellationToken = default)
    {
        await _context.Database.RunCommandAsync<BsonDocument>(
            new BsonDocument("ping", 1),
            cancellationToken: cancellationToken);
        return true;
    }
}

