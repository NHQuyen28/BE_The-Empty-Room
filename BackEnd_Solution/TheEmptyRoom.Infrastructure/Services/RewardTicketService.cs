using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Exceptions;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Services;

public static class RewardTicketErrorCodes
{
    public const string TicketNotFound = "TICKET_NOT_FOUND";
    public const string TicketAlreadyUsed = "TICKET_ALREADY_USED";
    public const string TicketRevoked = "TICKET_REVOKED";
    public const string SkinNotAvailable = "SKIN_NOT_AVAILABLE";
    public const string ItemAlreadyOwned = "ITEM_ALREADY_OWNED";
    public const string TicketAlreadyTerminal = "TICKET_ALREADY_TERMINAL";
    public const string InvalidQuantity = "TICKET_INVALID_QUANTITY";
    public const string InvalidTicketIds = "TICKET_INVALID_IDS";
    public const string InvalidBatchId = "TICKET_INVALID_BATCH_ID";
    public const string BatchNotFound = "TICKET_BATCH_NOT_FOUND";
    public const string BatchNoRevocable = "TICKET_BATCH_NO_REVOCABLE";
    public const string NotFriends = "NOT_FRIENDS";
    public const string TicketSelfTransfer = "TICKET_SELF_TRANSFER";
    public const string RecipientNotAvailable = "RECIPIENT_NOT_AVAILABLE";
    public const string TicketNotOwned = "TICKET_NOT_OWNED";
    public const string FriendAlreadyHasTicket = "FRIEND_ALREADY_HAS_TICKET";
    public const string UserNotFound = "USER_NOT_FOUND";
}

public class RewardTicketService : IRewardTicketService
{
    // Unambiguous readable alphabet (excludes 0, O, 1, I, L)
    internal const string CodeAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    private readonly IRewardTicketRepository _ticketRepository;
    private readonly IUserRepository _userRepository;
    private readonly ISkinRepository _skinRepository;
    private readonly IMongoTransactionRunner _transactionRunner;
    private readonly IAdminAuditLogRepository? _auditLogRepository;
    private readonly IFriendshipRepository? _friendshipRepository;
    private readonly ITicketTransferRepository? _transferRepository;
    private readonly ILogger<RewardTicketService> _logger;

    public RewardTicketService(
        IRewardTicketRepository ticketRepository,
        IUserRepository userRepository,
        ISkinRepository skinRepository,
        IMongoTransactionRunner transactionRunner,
        ILogger<RewardTicketService> logger,
        IAdminAuditLogRepository? auditLogRepository = null,
        IFriendshipRepository? friendshipRepository = null,
        ITicketTransferRepository? transferRepository = null)
    {
        _ticketRepository = ticketRepository;
        _userRepository = userRepository;
        _skinRepository = skinRepository;
        _transactionRunner = transactionRunner;
        _logger = logger;
        _auditLogRepository = auditLogRepository;
        _friendshipRepository = friendshipRepository;
        _transferRepository = transferRepository;
    }

    internal static string GenerateTicketCode() =>
        $"{GenerateSegment(4)}-{GenerateSegment(4)}";

    private static string GenerateSegment(int length)
    {
        Span<char> chars = stackalloc char[length];
        for (var i = 0; i < length; i++)
        {
            chars[i] = CodeAlphabet[RandomNumberGenerator.GetInt32(CodeAlphabet.Length)];
        }
        return new string(chars);
    }

    public async Task<RewardTicketClaimResult> ClaimTicketAsync(string userId, string username)
    {
        // Case 1: User already holds an active unused (CLAIMED) ticket
        var existing = await _ticketRepository.GetActiveClaimedByUserAsync(userId);
        if (existing is not null)
        {
            return new RewardTicketClaimResult
            {
                Status = "HAS_UNUSED_KEY",
                Code = existing.Code
            };
        }

        // Case 2: Atomically claim the oldest AVAILABLE ticket (FIFO)
        try
        {
            var claimed = await _ticketRepository.TryClaimNextAvailableAsync(userId, username);
            if (claimed is null)
            {
                return new RewardTicketClaimResult
                {
                    Status = "OUT_OF_STOCK",
                    Code = null
                };
            }

            _logger.LogInformation("User {UserId} claimed reward ticket {Code}.", userId, claimed.Code);
            return new RewardTicketClaimResult
            {
                Status = "CLAIMED",
                Code = claimed.Code
            };
        }
        catch (DuplicateActiveTicketClaimException)
        {
            // Parallel claim race from the SAME user hit ux_tickets_active_claimed_by_user:
            // safely return their existing active ticket instead of HTTP 500.
            var racedExisting = await _ticketRepository.GetActiveClaimedByUserAsync(userId);
            if (racedExisting is not null)
            {
                return new RewardTicketClaimResult
                {
                    Status = "HAS_UNUSED_KEY",
                    Code = racedExisting.Code
                };
            }

            return new RewardTicketClaimResult
            {
                Status = "OUT_OF_STOCK",
                Code = null
            };
        }
    }

    public async Task<RewardTicketMyKeyResult> GetMyKeyAsync(string userId)
    {
        var existing = await _ticketRepository.GetActiveClaimedByUserAsync(userId);
        if (existing is null)
        {
            return new RewardTicketMyKeyResult
            {
                HasKey = false,
                Status = "NO_KEY",
                Code = null
            };
        }

        return new RewardTicketMyKeyResult
        {
            HasKey = true,
            Status = "HAS_UNUSED_KEY",
            Code = existing.Code,
            ClaimedAt = existing.ClaimedAt,
            GiftedByUsername = existing.LastGiftedByUsername,
            GiftedAt = existing.LastGiftedAt
        };
    }

    public async Task<List<MyTicketItem>> GetMyTicketsAsync(string userId)
    {
        var tickets = await _ticketRepository.GetAllActiveClaimedByUserAsync(userId);
        return tickets.Select(t => new MyTicketItem
        {
            TicketId = t.Id ?? string.Empty,
            Code = t.Code,
            ClaimedAt = t.ClaimedAt,
            GiftedByUserId = t.LastGiftedByUserId,
            GiftedByUsername = t.LastGiftedByUsername,
            GiftedAt = t.LastGiftedAt,
            TransferCount = t.TransferCount
        }).ToList();
    }

    public async Task<RewardTicketRedeemResult> RedeemTicketAsync(
        string userId,
        string username,
        string code,
        string itemKey)
    {
        var normalizedCode = (code ?? string.Empty).Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(normalizedCode))
        {
            throw new RewardTicketException(
                StatusCodes.Status400BadRequest,
                RewardTicketErrorCodes.TicketNotFound,
                "Mã quà tặng không được để trống.");
        }

        var resolvedItemKey = (itemKey ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(resolvedItemKey))
        {
            throw new RewardTicketException(
                StatusCodes.Status400BadRequest,
                RewardTicketErrorCodes.SkinNotAvailable,
                "Vui lòng chọn trang phục muốn đổi.");
        }

        if (string.Equals(resolvedItemKey, DefaultSkins.DefaultCharacterId, StringComparison.OrdinalIgnoreCase))
        {
            throw new RewardTicketException(
                StatusCodes.Status400BadRequest,
                RewardTicketErrorCodes.SkinNotAvailable,
                $"Không thể dùng mã quà tặng để đổi trang phục mặc định '{DefaultSkins.DefaultCharacterId}'.");
        }

        async Task<RewardTicketRedeemResult> ExecuteRedeemAsync(IClientSessionHandle? session, CancellationToken _)
        {
            var ticket = await _ticketRepository.GetByCodeAsync(normalizedCode, session);
            if (ticket is null)
            {
                throw new RewardTicketException(
                    StatusCodes.Status404NotFound,
                    RewardTicketErrorCodes.TicketNotFound,
                    "Mã quà tặng không tồn tại.");
            }

            if (string.Equals(ticket.Status, RewardTicketStatus.Redeemed, StringComparison.OrdinalIgnoreCase))
            {
                throw new RewardTicketException(
                    StatusCodes.Status409Conflict,
                    RewardTicketErrorCodes.TicketAlreadyUsed,
                    "Mã quà tặng này đã được sử dụng.");
            }

            if (string.Equals(ticket.Status, RewardTicketStatus.Revoked, StringComparison.OrdinalIgnoreCase))
            {
                throw new RewardTicketException(
                    StatusCodes.Status400BadRequest,
                    RewardTicketErrorCodes.TicketRevoked,
                    "Mã quà tặng này đã bị thu hồi và không còn hiệu lực.");
            }

            // If ticket is CLAIMED by another user (e.g., gifted away), only its current holder can redeem it.
            if (string.Equals(ticket.Status, RewardTicketStatus.Claimed, StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(ticket.ClaimedByUserId) &&
                !string.Equals(ticket.ClaimedByUserId, userId, StringComparison.Ordinal))
            {
                throw new RewardTicketException(
                    StatusCodes.Status403Forbidden,
                    RewardTicketErrorCodes.TicketNotOwned,
                    "Mã quà tặng này hiện thuộc sở hữu của một tài khoản khác.");
            }

            var skin = await _skinRepository.GetByKeyAsync(resolvedItemKey, session);
            if (skin is null || !skin.IsActiveForPurchase())
            {
                throw new RewardTicketException(
                    StatusCodes.Status400BadRequest,
                    RewardTicketErrorCodes.SkinNotAvailable,
                    $"Trang phục '{resolvedItemKey}' không tồn tại hoặc hiện không khả dụng trong cửa hàng.");
            }

            var canonicalItemKey = skin.ItemKey.Trim().ToLowerInvariant();
            var user = await _userRepository.GetByIdAsync(userId, session);
            if (user is null)
            {
                throw new RewardTicketException(
                    StatusCodes.Status404NotFound,
                    RewardTicketErrorCodes.UserNotFound,
                    "Không tìm thấy tài khoản người dùng.");
            }

            if (user.OwnedItemKeys != null &&
                user.OwnedItemKeys.Contains(canonicalItemKey, StringComparer.OrdinalIgnoreCase))
            {
                // Do NOT consume ticket when user already owns the character!
                throw new RewardTicketException(
                    StatusCodes.Status409Conflict,
                    RewardTicketErrorCodes.ItemAlreadyOwned,
                    $"Bạn đã sở hữu trang phục '{skin.Name}'. Mã quà tặng của bạn vẫn được giữ nguyên.");
            }

            // Step 1 (Atomic): transition ticket AVAILABLE/CLAIMED -> REDEEMED (never deleted)
            var redeemedAt = DateTime.UtcNow;
            var redeemedTicket = await _ticketRepository.TryMarkRedeemedAsync(
                normalizedCode, userId, username, canonicalItemKey, redeemedAt, session);
            if (redeemedTicket is null)
            {
                throw new RewardTicketException(
                    StatusCodes.Status409Conflict,
                    RewardTicketErrorCodes.TicketAlreadyUsed,
                    "Mã quà tặng này vừa được sử dụng bởi một yêu cầu khác.");
            }

            // Step 2 (Atomic): add itemKey to User.OwnedItemKeys ONLY (never touch TotalSpent, OrderCount, or Skin.Revenue)
            var granted = await _userRepository.GrantFreeItemKeyAsync(userId, canonicalItemKey, session);
            if (!granted)
            {
                // Abort transaction so ticket is rolled back to its prior unclaimed/claimed state.
                throw new RewardTicketException(
                    StatusCodes.Status409Conflict,
                    RewardTicketErrorCodes.ItemAlreadyOwned,
                    $"Bạn đã sở hữu trang phục '{skin.Name}'. Mã quà tặng không bị tiêu thụ.");
            }

            var refreshedUser = await _userRepository.GetByIdAsync(userId, session);
            var ownedKeys = refreshedUser?.OwnedItemKeys ?? new List<string> { canonicalItemKey };

            return new RewardTicketRedeemResult
            {
                Code = redeemedTicket.Code,
                ItemKey = canonicalItemKey,
                RedeemedAt = redeemedAt,
                OwnedItemKeys = ownedKeys
            };
        }

        var result = await _transactionRunner.ExecuteInTransactionAsync(ExecuteRedeemAsync);

        _logger.LogInformation(
            "User {UserId} redeemed reward ticket {Code} for free item '{ItemKey}'.",
            userId, result.Code, result.ItemKey);

        return result;
    }

    public async Task<SendTicketToFriendResult> SendTicketToFriendAsync(
        string currentUserId,
        string currentUsername,
        string? ticketId,
        string? code,
        string friendUserId,
        string? message)
    {
        if (_friendshipRepository is null || _transferRepository is null)
            throw new InvalidOperationException("Friendship and transfer repositories are not configured.");

        var cleanFriendId = (friendUserId ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(cleanFriendId))
        {
            throw new RewardTicketException(
                StatusCodes.Status400BadRequest,
                RewardTicketErrorCodes.RecipientNotAvailable,
                "Vui lòng chọn bạn bè để tặng mã quà tặng.");
        }

        if (string.Equals(cleanFriendId, currentUserId, StringComparison.Ordinal))
        {
            throw new RewardTicketException(
                StatusCodes.Status400BadRequest,
                RewardTicketErrorCodes.TicketSelfTransfer,
                "Bạn không thể tự tặng mã quà tặng cho chính mình.");
        }

        var cleanTicketId = string.IsNullOrWhiteSpace(ticketId) ? null : ticketId.Trim();
        var cleanCode = string.IsNullOrWhiteSpace(code) ? null : code.Trim().ToUpperInvariant();
        if (cleanTicketId is null && cleanCode is null)
        {
            throw new RewardTicketException(
                StatusCodes.Status400BadRequest,
                RewardTicketErrorCodes.TicketNotFound,
                "Vui lòng cung cấp ticketId hoặc code cần tặng.");
        }

        var cleanMessage = string.IsNullOrWhiteSpace(message) ? null : message.Trim();
        if (cleanMessage is not null && cleanMessage.Length > 120)
        {
            cleanMessage = cleanMessage[..120];
        }

        async Task<SendTicketToFriendResult> ExecuteTransferAsync(IClientSessionHandle? session, CancellationToken _)
        {
            // 1. Verify ACCEPTED friendship
            var areFriends = await _friendshipRepository.AreFriendsAsync(currentUserId, cleanFriendId, session);
            if (!areFriends)
            {
                throw new RewardTicketException(
                    StatusCodes.Status403Forbidden,
                    RewardTicketErrorCodes.NotFriends,
                    "Bạn chỉ có thể tặng mã quà tặng cho người đã kết bạn.");
            }

            // 2. Verify recipient exists & is ACTIVE
            var friendUser = await _userRepository.GetByIdAsync(cleanFriendId, session);
            if (friendUser is null || !string.Equals(friendUser.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase))
            {
                throw new RewardTicketException(
                    StatusCodes.Status400BadRequest,
                    RewardTicketErrorCodes.RecipientNotAvailable,
                    "Tài khoản người nhận hiện không khả dụng.");
            }

            // 3. Option (b) guard: check if recipient already holds an active CLAIMED ticket
            var friendExistingTicket = await _ticketRepository.GetActiveClaimedByUserAsync(cleanFriendId, session);
            if (friendExistingTicket is not null)
            {
                throw new RewardTicketException(
                    StatusCodes.Status409Conflict,
                    RewardTicketErrorCodes.FriendAlreadyHasTicket,
                    $"Người chơi '{friendUser.Username}' hiện đã có 1 mã quà tặng chưa sử dụng.");
            }

            // 4. Atomic ownership transfer via FindOneAndUpdateAsync
            var transferredAt = DateTime.UtcNow;
            RewardTicket? transferred;
            try
            {
                transferred = await _ticketRepository.TryTransferOwnershipAsync(
                    cleanTicketId,
                    cleanCode,
                    currentUserId,
                    currentUsername,
                    cleanFriendId,
                    friendUser.Username,
                    transferredAt,
                    session);
            }
            catch (DuplicateActiveTicketClaimException)
            {
                throw new RewardTicketException(
                    StatusCodes.Status409Conflict,
                    RewardTicketErrorCodes.FriendAlreadyHasTicket,
                    $"Người chơi '{friendUser.Username}' hiện đã có 1 mã quà tặng chưa sử dụng.");
            }

            if (transferred is null)
            {
                var inspected = cleanTicketId is not null
                    ? await _ticketRepository.GetByIdAsync(cleanTicketId, session)
                    : await _ticketRepository.GetByCodeAsync(cleanCode!, session);

                if (inspected is null)
                {
                    throw new RewardTicketException(
                        StatusCodes.Status404NotFound,
                        RewardTicketErrorCodes.TicketNotFound,
                        "Không tìm thấy mã quà tặng.");
                }

                if (string.Equals(inspected.Status, RewardTicketStatus.Redeemed, StringComparison.OrdinalIgnoreCase))
                {
                    throw new RewardTicketException(
                        StatusCodes.Status409Conflict,
                        RewardTicketErrorCodes.TicketAlreadyUsed,
                        "Mã quà tặng này đã được sử dụng và không thể tặng.");
                }

                if (string.Equals(inspected.Status, RewardTicketStatus.Revoked, StringComparison.OrdinalIgnoreCase))
                {
                    throw new RewardTicketException(
                        StatusCodes.Status409Conflict,
                        RewardTicketErrorCodes.TicketRevoked,
                        "Mã quà tặng này đã bị thu hồi và không thể tặng.");
                }

                throw new RewardTicketException(
                    StatusCodes.Status403Forbidden,
                    RewardTicketErrorCodes.TicketNotOwned,
                    "Bạn không phải chủ sở hữu của mã quà tặng này.");
            }

            // 5. Record immutable transfer audit entry inside the SAME MongoDB transaction
            await _transferRepository.InsertAsync(new TicketTransfer
            {
                TicketId = transferred.Id ?? string.Empty,
                TicketCode = transferred.Code,
                FromUserId = currentUserId,
                FromUsername = currentUsername,
                ToUserId = cleanFriendId,
                ToUsername = friendUser.Username,
                Message = cleanMessage,
                TransferredAt = transferredAt
            }, session);

            return new SendTicketToFriendResult
            {
                TicketId = transferred.Id ?? string.Empty,
                Code = transferred.Code,
                ToUserId = cleanFriendId,
                ToUsername = friendUser.Username,
                Message = cleanMessage,
                TransferredAt = transferredAt
            };
        }

        var result = await _transactionRunner.ExecuteInTransactionAsync(ExecuteTransferAsync);

        _logger.LogInformation(
            "User {FromUserId} gifted reward ticket {Code} to friend {ToUserId}.",
            currentUserId, result.Code, result.ToUserId);

        return result;
    }

    public async Task<TicketTransferPageResult> GetTransfersAsync(
        string currentUserId,
        string? type = "all",
        int page = 1,
        int limit = 20)
    {
        if (_transferRepository is null)
            return new TicketTransferPageResult { Page = Math.Max(1, page), Limit = Math.Clamp(limit, 1, 50) };

        var safePage = Math.Max(1, page);
        var safeLimit = Math.Clamp(limit, 1, 50);
        var (items, totalCount) = await _transferRepository.GetPagedByUserAsync(currentUserId, type, safePage, safeLimit);

        return new TicketTransferPageResult
        {
            Items = items,
            TotalItems = totalCount,
            Page = safePage,
            Limit = safeLimit
        };
    }

    public async Task<RewardTicketGenerateResult> GenerateTicketsAsync(
        string adminId,
        string adminUsername,
        int quantity,
        string? note)
    {
        if (quantity < 1 || quantity > 500)
        {
            throw new RewardTicketException(
                StatusCodes.Status400BadRequest,
                RewardTicketErrorCodes.InvalidQuantity,
                "Số lượng mã tạo mỗi lần phải nằm trong khoảng từ 1 đến 500.");
        }

        var cleanNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        var batchId = $"BATCH-{DateTime.UtcNow:yyyyMMddHHmmss}-{GenerateSegment(4)}";
        var createdCodes = new List<string>(quantity);

        const int maxRetriesPerTicket = 10;
        for (var i = 0; i < quantity; i++)
        {
            var inserted = false;
            for (var attempt = 0; attempt < maxRetriesPerTicket; attempt++)
            {
                var code = GenerateTicketCode();
                var ticket = new RewardTicket
                {
                    Code = code,
                    Status = RewardTicketStatus.Available,
                    BatchId = batchId,
                    Note = cleanNote,
                    CreatedByAdminId = adminId,
                    CreatedAt = DateTime.UtcNow
                };

                try
                {
                    await _ticketRepository.InsertAsync(ticket);
                    createdCodes.Add(code);
                    inserted = true;
                    break;
                }
                catch (DuplicateTicketCodeException)
                {
                    _logger.LogWarning("Duplicate ticket code collision on attempt {Attempt}/{Max}; regenerating.", attempt + 1, maxRetriesPerTicket);
                }
            }

            if (!inserted)
            {
                throw new InvalidOperationException("Không thể sinh đủ mã quà tặng duy nhất. Vui lòng thử lại.");
            }
        }

        if (_auditLogRepository != null)
        {
            await _auditLogRepository.CreateAsync(new AdminAuditLog
            {
                AdminId = adminId,
                AdminUsername = adminUsername,
                Action = AdminAuditActions.GenerateTickets,
                TargetUserId = batchId,
                Details = $"quantity={quantity}; note={cleanNote ?? "n/a"}",
                CreatedAt = DateTime.UtcNow
            });
        }

        _logger.LogInformation(
            "Admin {AdminId} generated {Quantity} universal reward ticket(s) in batch {BatchId}.",
            adminId, quantity, batchId);

        return new RewardTicketGenerateResult
        {
            Quantity = createdCodes.Count,
            BatchId = batchId,
            Note = cleanNote,
            Codes = createdCodes
        };
    }

    public async Task<RewardTicketAdminPageResult> GetAdminTicketsAsync(
        string? status,
        string? search,
        int page,
        int limit)
    {
        var safePage = page < 1 ? 1 : page;
        var safeLimit = limit < 1 ? 20 : Math.Min(limit, 100);

        var (items, totalCount) = await _ticketRepository.GetPagedAsync(status, search, safePage, safeLimit);
        var summary = await _ticketRepository.GetStatusSummaryAsync();

        return new RewardTicketAdminPageResult
        {
            Items = items,
            TotalItems = totalCount,
            Page = safePage,
            Limit = safeLimit,
            Summary = summary
        };
    }

    public async Task<RewardTicket> RevokeTicketAsync(string adminId, string adminUsername, string ticketId)
    {
        var ticket = await _ticketRepository.GetByIdAsync(ticketId);
        if (ticket is null)
        {
            throw new RewardTicketException(
                StatusCodes.Status404NotFound,
                RewardTicketErrorCodes.TicketNotFound,
                $"Không tìm thấy mã quà tặng với ID '{ticketId}'.");
        }

        var previousStatus = ticket.Status;
        var revokedAt = DateTime.UtcNow;
        var revoked = await _ticketRepository.TryRevokeAsync(ticketId, adminId, revokedAt);
        if (!revoked)
        {
            throw new RewardTicketException(
                StatusCodes.Status409Conflict,
                RewardTicketErrorCodes.TicketAlreadyTerminal,
                $"Mã quà tặng '{ticket.Code}' đang ở trạng thái '{ticket.Status}' và không thể thu hồi.");
        }

        ticket.Status = RewardTicketStatus.Revoked;
        ticket.RevokedByAdminId = adminId;
        ticket.RevokedAt = revokedAt;

        if (_auditLogRepository != null)
        {
            await _auditLogRepository.CreateAsync(new AdminAuditLog
            {
                AdminId = adminId,
                AdminUsername = adminUsername,
                Action = AdminAuditActions.RevokeTicket,
                TargetUserId = ticketId,
                Details = $"code={ticket.Code}; previousStatus={previousStatus}",
                CreatedAt = DateTime.UtcNow
            });
        }

        _logger.LogInformation("Admin {AdminId} revoked reward ticket {Code} (previousStatus={PreviousStatus}).", adminId, ticket.Code, previousStatus);
        return ticket;
    }

    public async Task<RewardTicketBulkRevokeResult> BulkRevokeTicketsAsync(
        string adminId,
        string adminUsername,
        IReadOnlyCollection<string>? ticketIds,
        string? reason = null)
    {
        var distinctIds = (ticketIds ?? Array.Empty<string>())
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (distinctIds.Count == 0)
        {
            throw new RewardTicketException(
                StatusCodes.Status400BadRequest,
                RewardTicketErrorCodes.InvalidTicketIds,
                "Danh sách mã ticket cần thu hồi không được để trống.");
        }

        if (distinctIds.Count > 500)
        {
            throw new RewardTicketException(
                StatusCodes.Status400BadRequest,
                RewardTicketErrorCodes.InvalidTicketIds,
                "Chỉ được thu hồi tối đa 500 mã ticket trong một lần thao tác.");
        }

        var cleanReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        var revokedAt = DateTime.UtcNow;

        // Atomic UpdateManyAsync: ONLY transitions AVAILABLE/CLAIMED -> REVOKED; NEVER touches REDEEMED/REVOKED.
        var revokedCount = await _ticketRepository.RevokeManyByIdsAsync(distinctIds, adminId, revokedAt, cleanReason);

        // Post-update status classification for transparent reporting (even under concurrent redeems).
        var summary = await _ticketRepository.GetStatusSummaryByIdsAsync(distinctIds);
        var notFoundCount = Math.Max(0, distinctIds.Count - summary.Total);
        var skippedRedeemedCount = summary.Redeemed;
        var skippedAlreadyRevokedCount = Math.Max(0, summary.Revoked - revokedCount);
        var skippedCount = Math.Max(0, distinctIds.Count - revokedCount);

        if (_auditLogRepository != null)
        {
            var idPreview = string.Join(",", distinctIds.Take(10));
            if (distinctIds.Count > 10)
            {
                idPreview += $",...(+{distinctIds.Count - 10})";
            }

            await _auditLogRepository.CreateAsync(new AdminAuditLog
            {
                AdminId = adminId,
                AdminUsername = adminUsername,
                Action = AdminAuditActions.BulkRevokeTickets,
                TargetUserId = $"BULK({distinctIds.Count})",
                Reason = cleanReason,
                Details = $"requestedCount={distinctIds.Count}; revokedCount={revokedCount}; skippedCount={skippedCount}; skippedRedeemed={skippedRedeemedCount}; skippedAlreadyRevoked={skippedAlreadyRevokedCount}; notFound={notFoundCount}; ids=[{idPreview}]",
                CreatedAt = revokedAt
            });
        }

        _logger.LogInformation(
            "Admin {AdminId} bulk-revoked {RevokedCount}/{RequestedCount} tickets (skipped={SkippedCount}, redeemed={Redeemed}, alreadyRevoked={AlreadyRevoked}, notFound={NotFound}).",
            adminId, revokedCount, distinctIds.Count, skippedCount, skippedRedeemedCount, skippedAlreadyRevokedCount, notFoundCount);

        return new RewardTicketBulkRevokeResult
        {
            RequestedCount = distinctIds.Count,
            RevokedCount = revokedCount,
            SkippedCount = skippedCount,
            SkippedRedeemedCount = skippedRedeemedCount,
            SkippedAlreadyRevokedCount = skippedAlreadyRevokedCount,
            NotFoundCount = notFoundCount
        };
    }

    public async Task<RewardTicketBatchRevokeResult> RevokeBatchAsync(
        string adminId,
        string adminUsername,
        string batchId,
        string? reason = null)
    {
        var cleanBatchId = (batchId ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(cleanBatchId))
        {
            throw new RewardTicketException(
                StatusCodes.Status400BadRequest,
                RewardTicketErrorCodes.InvalidBatchId,
                "Mã lô (batchId) không được để trống.");
        }

        var cleanReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        var revokedAt = DateTime.UtcNow;

        // Atomic UpdateManyAsync on { BatchId, Status IN [AVAILABLE, CLAIMED] } (backed by ix_tickets_batch_status).
        var revokedCount = await _ticketRepository.RevokeByBatchIdAsync(cleanBatchId, adminId, revokedAt, cleanReason);

        var summary = await _ticketRepository.GetStatusSummaryByBatchIdAsync(cleanBatchId);
        if (summary.Total == 0)
        {
            throw new RewardTicketException(
                StatusCodes.Status404NotFound,
                RewardTicketErrorCodes.BatchNotFound,
                $"Không tìm thấy lô mã quà tặng '{cleanBatchId}'.");
        }

        var skippedRedeemedCount = summary.Redeemed;
        var skippedAlreadyRevokedCount = Math.Max(0, summary.Revoked - revokedCount);

        var result = new RewardTicketBatchRevokeResult
        {
            BatchId = cleanBatchId,
            TotalInBatch = summary.Total,
            RevokedCount = revokedCount,
            SkippedRedeemedCount = skippedRedeemedCount,
            SkippedAlreadyRevokedCount = skippedAlreadyRevokedCount
        };

        if (revokedCount == 0)
        {
            throw new RewardTicketException(
                StatusCodes.Status409Conflict,
                RewardTicketErrorCodes.BatchNoRevocable,
                $"Lô '{cleanBatchId}' không còn mã nào có thể thu hồi (đã sử dụng: {skippedRedeemedCount}, đã thu hồi trước đó: {skippedAlreadyRevokedCount}).",
                dataPayload: result);
        }

        if (_auditLogRepository != null)
        {
            await _auditLogRepository.CreateAsync(new AdminAuditLog
            {
                AdminId = adminId,
                AdminUsername = adminUsername,
                Action = AdminAuditActions.RevokeTicketBatch,
                TargetUserId = cleanBatchId,
                Reason = cleanReason,
                Details = $"batchId={cleanBatchId}; revokedCount={revokedCount}; totalInBatch={summary.Total}; skippedRedeemed={skippedRedeemedCount}; skippedAlreadyRevoked={skippedAlreadyRevokedCount}",
                CreatedAt = revokedAt
            });
        }

        _logger.LogInformation(
            "Admin {AdminId} revoked batch {BatchId}: revoked={RevokedCount}/{TotalInBatch} (redeemed={Redeemed}, alreadyRevoked={AlreadyRevoked}).",
            adminId, cleanBatchId, revokedCount, summary.Total, skippedRedeemedCount, skippedAlreadyRevokedCount);

        return result;
    }
}

