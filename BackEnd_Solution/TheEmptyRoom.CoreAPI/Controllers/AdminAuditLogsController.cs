using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.CoreAPI.Controllers;

[ApiController]
[Authorize(Roles = "admin,ADMIN")]
[Route("api/admin/audit-logs")]
public class AdminAuditLogsController : ControllerBase
{
    private readonly IAdminAuditLogRepository _auditLogRepository;

    public AdminAuditLogsController(IAdminAuditLogRepository auditLogRepository)
    {
        _auditLogRepository = auditLogRepository;
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<PagedResponse<AdminAuditLogResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAuditLogs(
        [FromQuery] string? action = null,
        [FromQuery] string? adminId = null,
        [FromQuery] string? targetId = null,
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null,
        [FromQuery] int page = 1,
        [FromQuery] int limit = 20)
    {
        var safePage = page < 1 ? 1 : page;
        var safeLimit = limit < 1 ? 20 : Math.Min(limit, 100);

        var (logs, totalCount) = await _auditLogRepository.GetPagedAsync(
            action,
            adminId,
            targetId,
            from,
            to,
            safePage,
            safeLimit);

        var items = logs.Select(l => new AdminAuditLogResponse
        {
            Id = l.Id ?? string.Empty,
            AdminId = l.AdminId,
            AdminUsername = l.AdminUsername,
            Action = l.Action,
            TargetUserId = l.TargetUserId,
            TargetUsername = l.TargetUsername,
            Reason = l.Reason,
            Duration = l.Duration,
            BannedUntil = l.BannedUntil,
            Details = l.Details,
            CreatedAt = l.CreatedAt
        }).ToList();

        var paged = PagedResponse<AdminAuditLogResponse>.Create(items, safePage, safeLimit, totalCount);
        return Ok(ApiResponse<PagedResponse<AdminAuditLogResponse>>.Ok(paged, "Admin audit logs retrieved successfully."));
    }

    [HttpGet("actions")]
    [ProducesResponseType(typeof(ApiResponse<List<string>>), StatusCodes.Status200OK)]
    public IActionResult GetAuditActions()
    {
        return Ok(ApiResponse<List<string>>.Ok(
            AdminAuditActions.All.ToList(),
            "Admin audit actions retrieved successfully."));
    }
}

