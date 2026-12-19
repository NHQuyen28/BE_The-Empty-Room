using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface IFriendshipRepository
{
    Task<Friendship?> GetByIdAsync(string id, IClientSessionHandle? session = null);
    Task<Friendship?> GetByPairKeyAsync(string userPairKey, IClientSessionHandle? session = null);
    Task<bool> AreFriendsAsync(string userId1, string userId2, IClientSessionHandle? session = null);
    Task<List<Friendship>> GetByUserAndTargetsAsync(string currentUserId, IReadOnlyCollection<string> targetUserIds);
    Task<List<Friendship>> GetAcceptedByUserAsync(string userId);
    Task<List<Friendship>> GetPendingByUserAsync(string userId);
    Task<Friendship> CreateAsync(Friendship friendship);
    Task<Friendship?> TryAcceptAsync(string friendshipId, string addresseeId, DateTime acceptedAt);
    Task<Friendship?> TryAutoAcceptByPairKeyAsync(string userPairKey, string expectedRequesterId, DateTime acceptedAt);
    Task<bool> DeleteByIdAsync(string friendshipId);
    Task<bool> DeleteAcceptedByPairKeyAsync(string userPairKey);
}

