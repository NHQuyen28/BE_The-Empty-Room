using System.Text.Json.Serialization;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.CoreAPI.DTOs.Responses;

public static class AuthErrorCodes
{
    public const string AuthBanned = "AUTH_BANNED";
    public const string AuthUnverified = "AUTH_UNVERIFIED";
    public const string SessionRevoked = "SESSION_REVOKED";
    public const string AlreadyOnline = "ALREADY_ONLINE";
    public const string AdminCannotBanSelf = "ADMIN_CANNOT_BAN_SELF";
    public const string AdminCannotBanAdmin = "ADMIN_CANNOT_BAN_ADMIN";
    public const string SkinDefaultProtected = "SKIN_DEFAULT_PROTECTED";
    public const string SkinHasSales = "SKIN_HAS_SALES";
    public const string SkinInvalidStatus = "SKIN_INVALID_STATUS";
    public const string SkinInvalidPrice = "SKIN_INVALID_PRICE";
    public const string PaymentPendingExists = "PAYMENT_PENDING_EXISTS";
    public const string OrderAlreadyTerminal = "ORDER_ALREADY_TERMINAL";
    public const string InternalServerError = "INTERNAL_SERVER_ERROR";
    public const string AiServiceError = "AI_SERVICE_ERROR";
    public const string NewsInvalidStatus = "NEWS_INVALID_STATUS";
    public const string ReconciliationNotFound = "RECONCILIATION_NOT_FOUND";
    public const string ReconciliationAlreadyResolved = "RECONCILIATION_ALREADY_RESOLVED";
    public const string ReconciliationInvalidType = "RECONCILIATION_INVALID_TYPE";
    public const string FriendSelfRequest = "FRIEND_SELF_REQUEST";
    public const string UserNotAvailable = "USER_NOT_AVAILABLE";
    public const string AlreadyFriends = "ALREADY_FRIENDS";
    public const string FriendRequestAlreadySent = "FRIEND_REQUEST_ALREADY_SENT";
    public const string NotFriends = "NOT_FRIENDS";
    public const string TicketSelfTransfer = "TICKET_SELF_TRANSFER";
    public const string RecipientNotAvailable = "RECIPIENT_NOT_AVAILABLE";
    public const string TicketNotOwned = "TICKET_NOT_OWNED";
    public const string FriendAlreadyHasTicket = "FRIEND_ALREADY_HAS_TICKET";
}

public class ApiResponse<T>
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public T? Data { get; set; }
    public List<string>? Errors { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ErrorCode { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TraceId { get; set; }

    public static ApiResponse<T> Ok(T? data, string message = "Success") =>
        new() { Success = true, Message = message, Data = data };

    public static ApiResponse<T> Fail(string message, List<string>? errors = null, string? errorCode = null, string? traceId = null) =>
        new() { Success = false, Message = message, Errors = errors ?? new List<string> { message }, ErrorCode = errorCode, TraceId = traceId };
}

/// <summary>
/// Backward-compatible error response extending ApiResponse&lt;object&gt; with standardized ErrorCode
/// while preserving legacy top-level fields parsed by Unity JsonUtility and Web Portal.
/// </summary>
public class AuthErrorResponse : ApiResponse<object>
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Code { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Platform { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? CanTakeover { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? RequiresOtp { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MaskedEmail { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public UserBanInfo? BanInfo { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? RequiresVerification { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Email { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Username { get; set; }
}
