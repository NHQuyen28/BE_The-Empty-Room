using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Repositories;

public class OtpTokenRepository : IOtpTokenRepository
{
    private readonly MongoDbContext _context;

    public OtpTokenRepository(MongoDbContext context)
    {
        _context = context;
    }

    public async Task<OtpToken?> GetAsync(string userId, string purpose)
    {
        return await _context.OtpTokens
            .Find(t => t.UserId == userId && t.Purpose == purpose)
            .FirstOrDefaultAsync();
    }

    public async Task UpsertAsync(OtpToken token)
    {
        var filter = Builders<OtpToken>.Filter.And(
            Builders<OtpToken>.Filter.Eq(t => t.UserId, token.UserId),
            Builders<OtpToken>.Filter.Eq(t => t.Purpose, token.Purpose));

        var update = Builders<OtpToken>.Update
            .Set(t => t.Code, token.Code)
            .Set(t => t.Attempts, token.Attempts)
            .Set(t => t.LastSentAt, token.LastSentAt)
            .Set(t => t.ExpiresAt, token.ExpiresAt)
            .SetOnInsert(t => t.CreatedAt, token.CreatedAt);

        await _context.OtpTokens.UpdateOneAsync(filter, update, new UpdateOptions { IsUpsert = true });
    }

    public async Task IncrementAttemptsAsync(string userId, string purpose)
    {
        var filter = Builders<OtpToken>.Filter.And(
            Builders<OtpToken>.Filter.Eq(t => t.UserId, userId),
            Builders<OtpToken>.Filter.Eq(t => t.Purpose, purpose));

        var update = Builders<OtpToken>.Update.Inc(t => t.Attempts, 1);
        await _context.OtpTokens.UpdateOneAsync(filter, update);
    }

    public async Task DeleteAsync(string userId, string purpose)
    {
        await _context.OtpTokens.DeleteOneAsync(t => t.UserId == userId && t.Purpose == purpose);
    }

    public async Task DeleteByUserIdAsync(string userId)
    {
        await _context.OtpTokens.DeleteManyAsync(t => t.UserId == userId);
    }
}
