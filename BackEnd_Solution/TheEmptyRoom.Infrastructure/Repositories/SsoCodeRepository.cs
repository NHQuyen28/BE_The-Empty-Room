using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Repositories;

public class SsoCodeRepository : ISsoCodeRepository
{
    private readonly MongoDbContext _context;

    public SsoCodeRepository(MongoDbContext context)
    {
        _context = context;
    }

    public async Task CreateAsync(SsoCode ssoCode)
    {
        await _context.SsoCodes.InsertOneAsync(ssoCode);
    }

    public async Task<SsoCode?> ConsumeAsync(string code, DateTime utcNow)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return null;
        }

        var filter = Builders<SsoCode>.Filter.And(
            Builders<SsoCode>.Filter.Eq(s => s.Code, code.Trim()),
            Builders<SsoCode>.Filter.Gt(s => s.ExpiresAt, utcNow));

        // Atomic single-use consume: prevents replay across concurrent requests and multiple server nodes.
        return await _context.SsoCodes.FindOneAndDeleteAsync(filter);
    }
}

