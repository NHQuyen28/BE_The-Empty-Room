using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Driver;
using TheEmptyRoom.CoreAPI.DTOs.Requests;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.Infrastructure.Exceptions;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;
using TheEmptyRoom.Infrastructure.Services;

namespace TheEmptyRoom.CoreAPI.Controllers;

[ApiController]
[Authorize(Roles = "admin,ADMIN")]
[Route("api/admin/reconciliations")]
public class AdminReconciliationsController : ControllerBase
{
    private readonly IPaymentReconciliationRepository _reconciliationRepository;
    private readonly IUserRepository _userRepository;
    private readonly IMongoTransactionRunner _transactionRunner;
    private readonly IAdminAuditLogRepository? _auditLogRepository;
    private readonly ILogger<AdminReconciliationsController> _logger;

    public AdminReconciliationsController(
        IPaymentReconciliationRepository reconciliationRepository,
        IUserRepository userRepository,
        IMongoTransactionRunner transactionRunner,
        ILogger<AdminReconciliationsController> logger,
        IAdminAuditLogRepository? auditLogRepository = null)
    {
        _reconciliationRepository = reconciliationRepository;
        _userRepository = userRepository;
        _transactionRunner = transactionRunner;
        _logger = logger;
        _auditLogRepository = auditLogRepository;
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<AdminReconciliationsListResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetReconciliations(
        [FromQuery] bool? needsManualReview = null,
        [FromQuery] string? search = null,
        [FromQuery] int page = 1,
        [FromQuery] int limit = 20)
    {
        var safePage = page < 1 ? 1 : page;
        var safeLimit = limit < 1 ? 20 : Math.Min(limit, 100);

        var (records, totalCount, pendingReviewCount) = await _reconciliationRepository.GetPagedAsync(
            needsManualReview,
            search,
            safePage,
            safeLimit);

        var totalPages = safeLimit > 0 ? (int)Math.Ceiling((double)totalCount / safeLimit) : 0;
        var response = new AdminReconciliationsListResponse
        {
            Items = records.Select(MapToResponse).ToList(),
            Page = safePage,
            Limit = safeLimit,
            TotalItems = totalCount,
            TotalPages = totalPages,
            PendingReviewCount = pendingReviewCount
        };

        return Ok(ApiResponse<AdminReconciliationsListResponse>.Ok(response, "Payment reconciliations retrieved successfully."));
    }

    [HttpPost("{id}/resolve")]
    [ProducesResponseType(typeof(ApiResponse<PaymentReconciliationResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ResolveReconciliation(string id, [FromBody] ResolveReconciliationRequest request)
    {
        var resolutionType = (request.ResolutionType ?? string.Empty).Trim().ToUpperInvariant();
        if (resolutionType != "GRANT_SKIN" && resolutionType != "REFUNDED")
        {
            return BadRequest(ApiResponse<object>.Fail(
                "resolutionType chỉ chấp nhận 'GRANT_SKIN' hoặc 'REFUNDED'.",
                errorCode: AuthErrorCodes.ReconciliationInvalidType,
                traceId: HttpContext.TraceIdentifier));
        }

        var resolutionNote = (request.Note ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(resolutionNote))
        {
            return BadRequest(ApiResponse<object>.Fail(
                "Ghi chú xử lý (note) là bắt buộc.",
                traceId: HttpContext.TraceIdentifier));
        }

        var adminId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
        var adminUsername = User.FindFirstValue(ClaimTypes.Name) ?? "admin";

        try
        {
            async Task<PaymentReconciliation> ExecuteResolveAsync(IClientSessionHandle? session, CancellationToken _)
            {
                var existing = await _reconciliationRepository.GetByIdAsync(id, session);
                if (existing is null)
                {
                    throw new RewardTicketException(
                        StatusCodes.Status404NotFound,
                        AuthErrorCodes.ReconciliationNotFound,
                        $"Không tìm thấy bản ghi đối soát với ID '{id}'.");
                }

                if (!existing.NeedsManualReview)
                {
                    throw new RewardTicketException(
                        StatusCodes.Status409Conflict,
                        AuthErrorCodes.ReconciliationAlreadyResolved,
                        $"Bản ghi đối soát đơn #{existing.OrderCode} đã được xử lý trước đó ({existing.ResolutionType}).");
                }

                if (resolutionType == "GRANT_SKIN")
                {
                    var user = await _userRepository.GetByIdAsync(existing.UserId, session);
                    if (user is null)
                    {
                        throw new RewardTicketException(
                            StatusCodes.Status404NotFound,
                            RewardTicketErrorCodes.UserNotFound,
                            $"Không tìm thấy tài khoản người dùng '{existing.UserId}' để cấp bù trang phục.");
                    }

                    var granted = await _userRepository.GrantFreeItemKeyAsync(existing.UserId, existing.ItemKey, session);
                    if (!granted)
                    {
                        throw new RewardTicketException(
                            StatusCodes.Status409Conflict,
                            RewardTicketErrorCodes.ItemAlreadyOwned,
                            $"Người chơi đã sở hữu trang phục '{existing.ItemKey}'. Vui lòng chọn phương án hoàn tiền ('REFUNDED').");
                    }
                }

                var resolved = await _reconciliationRepository.TryResolveAsync(
                    id,
                    resolutionType,
                    resolutionNote,
                    adminId,
                    adminUsername,
                    DateTime.UtcNow,
                    session);

                if (resolved is null)
                {
                    throw new RewardTicketException(
                        StatusCodes.Status409Conflict,
                        AuthErrorCodes.ReconciliationAlreadyResolved,
                        $"Bản ghi đối soát đơn #{existing.OrderCode} vừa được quản trị viên khác xử lý.");
                }

                return resolved;
            }

            var resolvedRecord = await _transactionRunner.ExecuteInTransactionAsync(ExecuteResolveAsync);

            if (_auditLogRepository != null)
            {
                await _auditLogRepository.CreateAsync(new AdminAuditLog
                {
                    AdminId = adminId,
                    AdminUsername = adminUsername,
                    Action = AdminAuditActions.ResolveReconciliation,
                    TargetUserId = resolvedRecord.UserId,
                    Reason = resolutionType,
                    Details = $"reconciliationId={resolvedRecord.Id}; orderCode={resolvedRecord.OrderCode}; itemKey={resolvedRecord.ItemKey}; amount={resolvedRecord.Amount}; note={resolutionNote}",
                    CreatedAt = DateTime.UtcNow
                });
            }

            _logger.LogInformation(
                "Admin {AdminId} resolved late-PAID reconciliation {ReconciliationId} (order={OrderCode}) with action {ResolutionType}.",
                adminId, resolvedRecord.Id, resolvedRecord.OrderCode, resolutionType);

            return Ok(ApiResponse<PaymentReconciliationResponse>.Ok(
                MapToResponse(resolvedRecord),
                $"Đã xử lý đối soát đơn #{resolvedRecord.OrderCode} ({resolutionType})."));
        }
        catch (RewardTicketException ex)
        {
            return StatusCode(
                ex.StatusCode,
                ApiResponse<object>.Fail(ex.Message, errorCode: ex.ErrorCode, traceId: HttpContext.TraceIdentifier));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error resolving reconciliation {ReconciliationId}. TraceId={TraceId}", id, HttpContext.TraceIdentifier);
            return StatusCode(
                StatusCodes.Status500InternalServerError,
                ApiResponse<object>.Fail(
                    "Đã xảy ra lỗi khi xử lý đối soát giao dịch.",
                    errorCode: AuthErrorCodes.InternalServerError,
                    traceId: HttpContext.TraceIdentifier));
        }
    }

    private static PaymentReconciliationResponse MapToResponse(PaymentReconciliation r) => new()
    {
        Id = r.Id ?? string.Empty,
        OrderCode = r.OrderCode,
        UserId = r.UserId,
        ItemKey = r.ItemKey,
        Amount = r.Amount,
        RawStatus = r.RawStatus,
        WebhookPayloadSummary = r.WebhookPayloadSummary,
        NeedsManualReview = r.NeedsManualReview,
        ResolutionType = r.ResolutionType,
        ResolutionNote = r.ResolutionNote,
        ResolvedByAdminId = r.ResolvedByAdminId,
        ResolvedByAdminUsername = r.ResolvedByAdminUsername,
        ResolvedAt = r.ResolvedAt,
        CreatedAt = r.CreatedAt
    };
}

