using MongoDB.Bson;
using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Exceptions;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Repositories;

public class FriendshipRepository : IFriendshipRepository
{
    private readonly MongoDbContext _context;

    public FriendshipRepository(MongoDbContext context)
    {
        _context = context;
    }

    public async Task<Friendship?> GetByIdAsync(string id, IClientSessionHandle? session = null)
    {
        if (!ObjectId.TryParse(id, out _))
            return null;

        var filter = Builders<Friendship>.Filter.Eq(f => f.Id, id);
        var query = session is not null
            ? _context.Friendships.Find(session, filter)
            : _context.Friendships.Find(filter);
        return await query.FirstOrDefaultAsync();
    }

    public async Task<Friendship?> GetByPairKeyAsync(string userPairKey, IClientSessionHandle? session = null)
    {
        if (string.IsNullOrWhiteSpace(userPairKey))
            return null;

        var filter = Builders<Friendship>.Filter.Eq(f => f.UserPairKey, userPairKey);
        var query = session is not null
            ? _context.Friendships.Find(session, filter)
            : _context.Friendships.Find(filter);
        return await query.FirstOrDefaultAsync();
    }

    public async Task<bool> AreFriendsAsync(string userId1, string userId2, IClientSessionHandle? session = null)
    {
        if (string.IsNullOrWhiteSpace(userId1) || string.IsNullOrWhiteSpace(userId2))
            return false;

        var pairKey = Friendship.BuildPairKey(userId1, userId2);
        var filter = Builders<Friendship>.Filter.And(
            Builders<Friendship>.Filter.Eq(f => f.UserPairKey, pairKey),
            Builders<Friendship>.Filter.Eq(f => f.Status, FriendshipStatus.Accepted));

        var count = session is not null
            ? await _context.Friendships.CountDocumentsAsync(session, filter)
            : await _context.Friendships.CountDocumentsAsync(filter);

        return count > 0;
    }

    public async Task<List<Friendship>> GetByUserAndTargetsAsync(string currentUserId, IReadOnlyCollection<string> targetUserIds)
    {
        if (string.IsNullOrWhiteSpace(currentUserId) || targetUserIds.Count == 0)
            return new List<Friendship>();

        var pairKeys = targetUserIds
            .Where(id => !string.IsNullOrWhiteSpace(id) && !string.Equals(id, currentUserId, StringComparison.Ordinal))
            .Select(id => Friendship.BuildPairKey(currentUserId, id))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (pairKeys.Count == 0)
            return new List<Friendship>();

        var filter = Builders<Friendship>.Filter.In(f => f.UserPairKey, pairKeys);
        return await _context.Friendships.Find(filter).ToListAsync();
    }

    public async Task<List<Friendship>> GetAcceptedByUserAsync(string userId)
    {
        if (string.IsNullOrWhiteSpace(userId))
            return new List<Friendship>();

        var filter = Builders<Friendship>.Filter.And(
            Builders<Friendship>.Filter.Eq(f => f.Status, FriendshipStatus.Accepted),
            Builders<Friendship>.Filter.Or(
                Builders<Friendship>.Filter.Eq(f => f.RequesterId, userId),
                Builders<Friendship>.Filter.Eq(f => f.AddresseeId, userId)));

        return await _context.Friendships
            .Find(filter)
            .Sort(Builders<Friendship>.Sort.Descending(f => f.AcceptedAt).Descending(f => f.CreatedAt))
            .ToListAsync();
    }

    public async Task<List<Friendship>> GetPendingByUserAsync(string userId)
    {
        if (string.IsNullOrWhiteSpace(userId))
            return new List<Friendship>();

        var filter = Builders<Friendship>.Filter.And(
            Builders<Friendship>.Filter.Eq(f => f.Status, FriendshipStatus.Pending),
            Builders<Friendship>.Filter.Or(
                Builders<Friendship>.Filter.Eq(f => f.RequesterId, userId),
                Builders<Friendship>.Filter.Eq(f => f.AddresseeId, userId)));

        return await _context.Friendships
            .Find(filter)
            .Sort(Builders<Friendship>.Sort.Descending(f => f.CreatedAt).Descending(f => f.Id))
            .ToListAsync();
    }

    public async Task<Friendship> CreateAsync(Friendship friendship)
    {
        try
        {
            await _context.Friendships.InsertOneAsync(friendship);
            return friendship;
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Code == 11000 || ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            throw new DuplicateFriendshipException($"Friendship pair '{friendship.UserPairKey}' already exists.", ex);
        }
    }

    public async Task<Friendship?> TryAcceptAsync(string friendshipId, string addresseeId, DateTime acceptedAt)
    {
        if (!ObjectId.TryParse(friendshipId, out _))
            return null;

        var filter = Builders<Friendship>.Filter.And(
            Builders<Friendship>.Filter.Eq(f => f.Id, friendshipId),
            Builders<Friendship>.Filter.Eq(f => f.AddresseeId, addresseeId),
            Builders<Friendship>.Filter.Eq(f => f.Status, FriendshipStatus.Pending));

        var update = Builders<Friendship>.Update
            .Set(f => f.Status, FriendshipStatus.Accepted)
            .Set(f => f.AcceptedAt, acceptedAt)
            .Set(f => f.UpdatedAt, acceptedAt);

        return await _context.Friendships.FindOneAndUpdateAsync(
            filter,
            update,
            new FindOneAndUpdateOptions<Friendship> { ReturnDocument = ReturnDocument.After });
    }

    public async Task<Friendship?> TryAutoAcceptByPairKeyAsync(string userPairKey, string expectedRequesterId, DateTime acceptedAt)
    {
        var filter = Builders<Friendship>.Filter.And(
            Builders<Friendship>.Filter.Eq(f => f.UserPairKey, userPairKey),
            Builders<Friendship>.Filter.Eq(f => f.RequesterId, expectedRequesterId),
            Builders<Friendship>.Filter.Eq(f => f.Status, FriendshipStatus.Pending));

        var update = Builders<Friendship>.Update
            .Set(f => f.Status, FriendshipStatus.Accepted)
            .Set(f => f.AcceptedAt, acceptedAt)
            .Set(f => f.UpdatedAt, acceptedAt);

        return await _context.Friendships.FindOneAndUpdateAsync(
            filter,
            update,
            new FindOneAndUpdateOptions<Friendship> { ReturnDocument = ReturnDocument.After });
    }

    public async Task<bool> DeleteByIdAsync(string friendshipId)
    {
        if (!ObjectId.TryParse(friendshipId, out _))
            return false;

        var result = await _context.Friendships.DeleteOneAsync(f => f.Id == friendshipId);
        return result.DeletedCount > 0;
    }

    public async Task<bool> DeleteAcceptedByPairKeyAsync(string userPairKey)
    {
        var filter = Builders<Friendship>.Filter.And(
            Builders<Friendship>.Filter.Eq(f => f.UserPairKey, userPairKey),
            Builders<Friendship>.Filter.Eq(f => f.Status, FriendshipStatus.Accepted));

        var result = await _context.Friendships.DeleteOneAsync(filter);
        return result.DeletedCount > 0;
    }
}

