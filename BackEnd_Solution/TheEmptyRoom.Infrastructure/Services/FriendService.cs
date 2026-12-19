using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using TheEmptyRoom.Infrastructure.Exceptions;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Services;

public static class FriendErrorCodes
{
    public const string FriendSelfRequest = "FRIEND_SELF_REQUEST";
    public const string UserNotFound = "USER_NOT_FOUND";
    public const string UserNotAvailable = "USER_NOT_AVAILABLE";
    public const string AlreadyFriends = "ALREADY_FRIENDS";
    public const string FriendRequestAlreadySent = "FRIEND_REQUEST_ALREADY_SENT";
    public const string FriendRequestNotFound = "FRIEND_REQUEST_NOT_FOUND";
    public const string FriendRequestForbidden = "FRIEND_REQUEST_FORBIDDEN";
    public const string NotFriends = "NOT_FRIENDS";
}

public class FriendService : IFriendService
{
    private readonly IFriendshipRepository _friendshipRepository;
    private readonly IUserRepository _userRepository;
    private readonly ILogger<FriendService> _logger;

    public FriendService(
        IFriendshipRepository friendshipRepository,
        IUserRepository userRepository,
        ILogger<FriendService> logger)
    {
        _friendshipRepository = friendshipRepository;
        _userRepository = userRepository;
        _logger = logger;
    }

    public async Task<List<FriendSearchItem>> SearchUsersAsync(string currentUserId, string? keyword, int limit = 10)
    {
        var clean = (keyword ?? string.Empty).Trim();
        if (clean.Length < 2)
            return new List<FriendSearchItem>();

        var safeLimit = Math.Clamp(limit, 1, 20);
        var users = await _userRepository.SearchActiveByUsernameAsync(clean, currentUserId, safeLimit);
        if (users.Count == 0)
            return new List<FriendSearchItem>();

        var targetIds = users.Where(u => !string.IsNullOrWhiteSpace(u.Id)).Select(u => u.Id!).ToList();
        var friendships = await _friendshipRepository.GetByUserAndTargetsAsync(currentUserId, targetIds);
        var pairMap = friendships.ToDictionary(f => f.UserPairKey, StringComparer.Ordinal);

        var results = new List<FriendSearchItem>(users.Count);
        foreach (var user in users)
        {
            if (string.IsNullOrWhiteSpace(user.Id))
                continue;

            var pairKey = Friendship.BuildPairKey(currentUserId, user.Id);
            var relationStatus = FriendRelationStatus.None;
            string? friendshipId = null;

            if (pairMap.TryGetValue(pairKey, out var rel))
            {
                friendshipId = rel.Id;
                if (string.Equals(rel.Status, FriendshipStatus.Accepted, StringComparison.Ordinal))
                {
                    relationStatus = FriendRelationStatus.Friend;
                }
                else if (string.Equals(rel.RequesterId, currentUserId, StringComparison.Ordinal))
                {
                    relationStatus = FriendRelationStatus.PendingSent;
                }
                else
                {
                    relationStatus = FriendRelationStatus.PendingReceived;
                }
            }

            results.Add(new FriendSearchItem
            {
                UserId = user.Id,
                Username = user.Username,
                DisplayName = user.DisplayName,
                RelationStatus = relationStatus,
                FriendshipId = friendshipId
            });
        }

        return results;
    }

    public async Task<(List<FriendItem> Items, long TotalCount, int Page, int Limit)> GetFriendsAsync(
        string currentUserId,
        string? search = null,
        int page = 1,
        int limit = 20)
    {
        var safePage = Math.Max(1, page);
        var safeLimit = Math.Clamp(limit, 1, 50);

        var accepted = await _friendshipRepository.GetAcceptedByUserAsync(currentUserId);
        if (accepted.Count == 0)
            return (new List<FriendItem>(), 0, safePage, safeLimit);

        var friendUserIds = accepted
            .Select(f => string.Equals(f.RequesterId, currentUserId, StringComparison.Ordinal) ? f.AddresseeId : f.RequesterId)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var users = await _userRepository.GetByIdsAsync(friendUserIds);
        var userMap = users.Where(u => !string.IsNullOrWhiteSpace(u.Id))
            .ToDictionary(u => u.Id!, StringComparer.Ordinal);

        var cleanSearch = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        var items = new List<FriendItem>(accepted.Count);

        foreach (var rel in accepted)
        {
            var friendId = string.Equals(rel.RequesterId, currentUserId, StringComparison.Ordinal)
                ? rel.AddresseeId
                : rel.RequesterId;

            if (!userMap.TryGetValue(friendId, out var friendUser))
                continue;

            if (cleanSearch is not null &&
                !friendUser.Username.Contains(cleanSearch, StringComparison.OrdinalIgnoreCase) &&
                !(friendUser.DisplayName?.Contains(cleanSearch, StringComparison.OrdinalIgnoreCase) ?? false))
            {
                continue;
            }

            items.Add(new FriendItem
            {
                FriendshipId = rel.Id ?? string.Empty,
                UserId = friendId,
                Username = friendUser.Username,
                DisplayName = friendUser.DisplayName,
                FriendsSince = rel.AcceptedAt ?? rel.CreatedAt
            });
        }

        var totalCount = (long)items.Count;
        var paged = items.Skip((safePage - 1) * safeLimit).Take(safeLimit).ToList();
        return (paged, totalCount, safePage, safeLimit);
    }

    public async Task<FriendRequestsSummary> GetFriendRequestsAsync(string currentUserId)
    {
        var pending = await _friendshipRepository.GetPendingByUserAsync(currentUserId);
        if (pending.Count == 0)
            return new FriendRequestsSummary();

        var otherUserIds = pending
            .Select(f => string.Equals(f.RequesterId, currentUserId, StringComparison.Ordinal) ? f.AddresseeId : f.RequesterId)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var users = await _userRepository.GetByIdsAsync(otherUserIds);
        var userMap = users.Where(u => !string.IsNullOrWhiteSpace(u.Id))
            .ToDictionary(u => u.Id!, StringComparer.Ordinal);

        var incoming = new List<FriendRequestItem>();
        var outgoing = new List<FriendRequestItem>();

        foreach (var rel in pending)
        {
            var isIncoming = string.Equals(rel.AddresseeId, currentUserId, StringComparison.Ordinal);
            var otherId = isIncoming ? rel.RequesterId : rel.AddresseeId;
            if (!userMap.TryGetValue(otherId, out var otherUser))
                continue;

            var dto = new FriendRequestItem
            {
                FriendshipId = rel.Id ?? string.Empty,
                UserId = otherId,
                Username = otherUser.Username,
                DisplayName = otherUser.DisplayName,
                CreatedAt = rel.CreatedAt
            };

            if (isIncoming) incoming.Add(dto);
            else outgoing.Add(dto);
        }

        return new FriendRequestsSummary
        {
            Incoming = incoming,
            Outgoing = outgoing
        };
    }

    public async Task<SendFriendRequestResult> SendFriendRequestAsync(
        string currentUserId,
        string? targetUserId,
        string? targetUsername)
    {
        User? targetUser = null;
        if (!string.IsNullOrWhiteSpace(targetUserId))
        {
            var trimmedId = targetUserId.Trim();
            if (string.Equals(trimmedId, currentUserId, StringComparison.Ordinal))
            {
                throw new FriendException(
                    StatusCodes.Status400BadRequest,
                    FriendErrorCodes.FriendSelfRequest,
                    "Bạn không thể gửi lời mời kết bạn cho chính mình.");
            }
            targetUser = await _userRepository.GetByIdAsync(trimmedId);
        }
        else if (!string.IsNullOrWhiteSpace(targetUsername))
        {
            targetUser = await _userRepository.GetByUsernameAsync(targetUsername.Trim());
        }
        else
        {
            throw new FriendException(
                StatusCodes.Status400BadRequest,
                FriendErrorCodes.UserNotFound,
                "Vui lòng cung cấp targetUserId hoặc targetUsername.");
        }

        if (targetUser is null || string.IsNullOrWhiteSpace(targetUser.Id))
        {
            throw new FriendException(
                StatusCodes.Status404NotFound,
                FriendErrorCodes.UserNotFound,
                "Không tìm thấy người chơi này.");
        }

        if (string.Equals(targetUser.Id, currentUserId, StringComparison.Ordinal))
        {
            throw new FriendException(
                StatusCodes.Status400BadRequest,
                FriendErrorCodes.FriendSelfRequest,
                "Bạn không thể gửi lời mời kết bạn cho chính mình.");
        }

        if (!string.Equals(targetUser.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase))
        {
            throw new FriendException(
                StatusCodes.Status400BadRequest,
                FriendErrorCodes.UserNotAvailable,
                "Tài khoản người chơi này hiện không khả dụng để kết bạn.");
        }

        var pairKey = Friendship.BuildPairKey(currentUserId, targetUser.Id);
        var now = DateTime.UtcNow;

        async Task<SendFriendRequestResult> HandleExistingAsync(Friendship existing)
        {
            if (string.Equals(existing.Status, FriendshipStatus.Accepted, StringComparison.Ordinal))
            {
                throw new FriendException(
                    StatusCodes.Status409Conflict,
                    FriendErrorCodes.AlreadyFriends,
                    $"Bạn và '{targetUser.Username}' đã là bạn bè.");
            }

            if (string.Equals(existing.RequesterId, currentUserId, StringComparison.Ordinal))
            {
                throw new FriendException(
                    StatusCodes.Status409Conflict,
                    FriendErrorCodes.FriendRequestAlreadySent,
                    $"Bạn đã gửi lời mời kết bạn cho '{targetUser.Username}' trước đó.");
            }

            // Cross-request: target already sent a request to currentUser -> atomically auto-accept!
            var upgraded = await _friendshipRepository.TryAutoAcceptByPairKeyAsync(pairKey, targetUser.Id, now);
            if (upgraded is null)
            {
                throw new FriendException(
                    StatusCodes.Status409Conflict,
                    FriendErrorCodes.AlreadyFriends,
                    $"Bạn và '{targetUser.Username}' đã là bạn bè.");
            }

            _logger.LogInformation("Auto-accepted cross friend request between {UserA} and {UserB}.", currentUserId, targetUser.Id);
            return new SendFriendRequestResult
            {
                FriendshipId = upgraded.Id ?? string.Empty,
                Status = FriendshipStatus.Accepted,
                AutoAccepted = true,
                FriendUserId = targetUser.Id,
                FriendUsername = targetUser.Username
            };
        }

        var existing = await _friendshipRepository.GetByPairKeyAsync(pairKey);
        if (existing is not null)
            return await HandleExistingAsync(existing);

        var newFriendship = new Friendship
        {
            UserPairKey = pairKey,
            RequesterId = currentUserId,
            AddresseeId = targetUser.Id,
            Status = FriendshipStatus.Pending,
            CreatedAt = now,
            UpdatedAt = now
        };

        try
        {
            var created = await _friendshipRepository.CreateAsync(newFriendship);
            return new SendFriendRequestResult
            {
                FriendshipId = created.Id ?? string.Empty,
                Status = FriendshipStatus.Pending,
                AutoAccepted = false,
                FriendUserId = targetUser.Id,
                FriendUsername = targetUser.Username
            };
        }
        catch (DuplicateFriendshipException)
        {
            var raced = await _friendshipRepository.GetByPairKeyAsync(pairKey);
            if (raced is not null)
                return await HandleExistingAsync(raced);

            throw new FriendException(
                StatusCodes.Status409Conflict,
                FriendErrorCodes.FriendRequestAlreadySent,
                "Lời mời kết bạn đã tồn tại.");
        }
    }

    public async Task<FriendItem> AcceptRequestAsync(string currentUserId, string friendshipId)
    {
        var existing = await _friendshipRepository.GetByIdAsync(friendshipId);
        if (existing is null)
        {
            throw new FriendException(
                StatusCodes.Status404NotFound,
                FriendErrorCodes.FriendRequestNotFound,
                "Không tìm thấy lời mời kết bạn.");
        }

        if (!string.Equals(existing.AddresseeId, currentUserId, StringComparison.Ordinal))
        {
            throw new FriendException(
                StatusCodes.Status403Forbidden,
                FriendErrorCodes.FriendRequestForbidden,
                "Bạn không có quyền chấp nhận lời mời kết bạn này.");
        }

        if (string.Equals(existing.Status, FriendshipStatus.Accepted, StringComparison.Ordinal))
        {
            throw new FriendException(
                StatusCodes.Status409Conflict,
                FriendErrorCodes.AlreadyFriends,
                "Lời mời kết bạn này đã được chấp nhận trước đó.");
        }

        var now = DateTime.UtcNow;
        var accepted = await _friendshipRepository.TryAcceptAsync(friendshipId, currentUserId, now);
        if (accepted is null)
        {
            throw new FriendException(
                StatusCodes.Status409Conflict,
                FriendErrorCodes.AlreadyFriends,
                "Lời mời kết bạn không còn ở trạng thái chờ.");
        }

        var requester = await _userRepository.GetByIdAsync(accepted.RequesterId);
        return new FriendItem
        {
            FriendshipId = accepted.Id ?? string.Empty,
            UserId = accepted.RequesterId,
            Username = requester?.Username ?? string.Empty,
            DisplayName = requester?.DisplayName,
            FriendsSince = accepted.AcceptedAt ?? now
        };
    }

    public async Task RejectRequestAsync(string currentUserId, string friendshipId)
    {
        var existing = await _friendshipRepository.GetByIdAsync(friendshipId);
        if (existing is null)
        {
            throw new FriendException(
                StatusCodes.Status404NotFound,
                FriendErrorCodes.FriendRequestNotFound,
                "Không tìm thấy lời mời kết bạn.");
        }

        if (!string.Equals(existing.AddresseeId, currentUserId, StringComparison.Ordinal))
        {
            throw new FriendException(
                StatusCodes.Status403Forbidden,
                FriendErrorCodes.FriendRequestForbidden,
                "Bạn không có quyền từ chối lời mời kết bạn này.");
        }

        if (!string.Equals(existing.Status, FriendshipStatus.Pending, StringComparison.Ordinal))
        {
            throw new FriendException(
                StatusCodes.Status409Conflict,
                FriendErrorCodes.AlreadyFriends,
                "Không thể từ chối lời mời đã được chấp nhận.");
        }

        await _friendshipRepository.DeleteByIdAsync(friendshipId);
    }

    public async Task CancelSentRequestAsync(string currentUserId, string friendshipId)
    {
        var existing = await _friendshipRepository.GetByIdAsync(friendshipId);
        if (existing is null)
        {
            throw new FriendException(
                StatusCodes.Status404NotFound,
                FriendErrorCodes.FriendRequestNotFound,
                "Không tìm thấy lời mời kết bạn.");
        }

        if (!string.Equals(existing.RequesterId, currentUserId, StringComparison.Ordinal))
        {
            throw new FriendException(
                StatusCodes.Status403Forbidden,
                FriendErrorCodes.FriendRequestForbidden,
                "Bạn không có quyền hủy lời mời kết bạn của người khác.");
        }

        if (!string.Equals(existing.Status, FriendshipStatus.Pending, StringComparison.Ordinal))
        {
            throw new FriendException(
                StatusCodes.Status409Conflict,
                FriendErrorCodes.AlreadyFriends,
                "Lời mời kết bạn này đã được chấp nhận.");
        }

        await _friendshipRepository.DeleteByIdAsync(friendshipId);
    }

    public async Task UnfriendAsync(string currentUserId, string friendUserId)
    {
        if (string.IsNullOrWhiteSpace(friendUserId))
        {
            throw new FriendException(
                StatusCodes.Status404NotFound,
                FriendErrorCodes.NotFriends,
                "Không tìm thấy quan hệ bạn bè.");
        }

        var pairKey = Friendship.BuildPairKey(currentUserId, friendUserId.Trim());
        var deleted = await _friendshipRepository.DeleteAcceptedByPairKeyAsync(pairKey);
        if (!deleted)
        {
            throw new FriendException(
                StatusCodes.Status404NotFound,
                FriendErrorCodes.NotFriends,
                "Hai tài khoản hiện không phải là bạn bè.");
        }
    }
}

