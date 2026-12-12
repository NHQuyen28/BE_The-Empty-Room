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

    public async Task<OtpConsumeStatus> ValidateAndConsumeAtomicAsync(
        string userId,
        string purpose,
        string inputCode,
        DateTime utcNow,
        int maxAttempts,
        bool deleteOnSuccess = true)
    {
        var trimmedCode = inputCode?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmedCode))
        {
            return OtpConsumeStatus.InvalidCode;
        }

        // 1. Atomic match + consume: only succeeds if exact code matches, not expired, and attempts < maxAttempts.
        var validFilter = Builders<OtpToken>.Filter.And(
            Builders<OtpToken>.Filter.Eq(t => t.UserId, userId),
            Builders<OtpToken>.Filter.Eq(t => t.Purpose, purpose),
            Builders<OtpToken>.Filter.Eq(t => t.Code, trimmedCode),
            Builders<OtpToken>.Filter.Gt(t => t.ExpiresAt, utcNow),
            Builders<OtpToken>.Filter.Lt(t => t.Attempts, maxAttempts));

        OtpToken? matched = deleteOnSuccess
            ? await _context.OtpTokens.FindOneAndDeleteAsync(validFilter)
            : await _context.OtpTokens.Find(validFilter).FirstOrDefaultAsync();

        if (matched is not null)
        {
            return OtpConsumeStatus.Success;
        }

        // 2. If already locked (attempts >= maxAttempts), delete atomically and report LockedOut.
        var lockedFilter = Builders<OtpToken>.Filter.And(
            Builders<OtpToken>.Filter.Eq(t => t.UserId, userId),
            Builders<OtpToken>.Filter.Eq(t => t.Purpose, purpose),
            Builders<OtpToken>.Filter.Gte(t => t.Attempts, maxAttempts));

        var lockedDoc = await _context.OtpTokens.FindOneAndDeleteAsync(lockedFilter);
        if (lockedDoc is not null)
        {
            return OtpConsumeStatus.LockedOut;
        }

        // 3. Atomic attempt increment on active (non-expired) token with wrong code.
        var activeWrongCodeFilter = Builders<OtpToken>.Filter.And(
            Builders<OtpToken>.Filter.Eq(t => t.UserId, userId),
            Builders<OtpToken>.Filter.Eq(t => t.Purpose, purpose),
            Builders<OtpToken>.Filter.Gt(t => t.ExpiresAt, utcNow),
            Builders<OtpToken>.Filter.Lt(t => t.Attempts, maxAttempts));

        var incremented = await _context.OtpTokens.FindOneAndUpdateAsync(
            activeWrongCodeFilter,
            Builders<OtpToken>.Update.Inc(t => t.Attempts, 1),
            new FindOneAndUpdateOptions<OtpToken> { ReturnDocument = ReturnDocument.After });

        if (incremented is null)
        {
            return OtpConsumeStatus.NotFoundOrExpired;
        }

        if (incremented.Attempts >= maxAttempts)
        {
            await _context.OtpTokens.DeleteOneAsync(t => t.UserId == userId && t.Purpose == purpose);
            return OtpConsumeStatus.LockedOut;
        }

        return OtpConsumeStatus.InvalidCode;
    }
}
