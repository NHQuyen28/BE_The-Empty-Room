using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface IFriendService
{
    Task<List<FriendSearchItem>> SearchUsersAsync(string currentUserId, string? keyword, int limit = 10);
    Task<(List<FriendItem> Items, long TotalCount, int Page, int Limit)> GetFriendsAsync(string currentUserId, string? search = null, int page = 1, int limit = 20);
    Task<FriendRequestsSummary> GetFriendRequestsAsync(string currentUserId);
    Task<SendFriendRequestResult> SendFriendRequestAsync(string currentUserId, string? targetUserId, string? targetUsername);
    Task<FriendItem> AcceptRequestAsync(string currentUserId, string friendshipId);
    Task RejectRequestAsync(string currentUserId, string friendshipId);
    Task CancelSentRequestAsync(string currentUserId, string friendshipId);
    Task UnfriendAsync(string currentUserId, string friendUserId);
}

