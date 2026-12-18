using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Dtos;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Audit.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}")]
[Authorize]
[ModuleOwner("audit")]
public sealed class LoginLogsController : ControllerBase
{
    private static readonly HashSet<string> AllowedEventTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        LoginEventTypes.LoginSuccess,
        LoginEventTypes.LoginFailure,
        LoginEventTypes.AccountLocked,
        LoginEventTypes.Logout,
        LoginEventTypes.SessionRevoked
    };

    private readonly AppDbContext _dbContext;
    private readonly IAuthorizationScopeService _authScope;
    private readonly TimeProvider _timeProvider;

    public LoginLogsController(
        AppDbContext dbContext,
        IAuthorizationScopeService authScope,
        TimeProvider? timeProvider = null)
    {
        _dbContext = dbContext;
        _authScope = authScope;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    [HttpGet("login-logs")]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<PagedResult<LoginLogDto>>> List(
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromQuery] string? userName,
        [FromQuery] Guid? userId,
        [FromQuery] string? eventType,
        [FromQuery] string? clientIp,
        [FromQuery] DateTime? fromUtc,
        [FromQuery] DateTime? toUtc,
        CancellationToken ct)
    {
        await _authScope.RequirePermissionAndScopeAsync(User.GetRequiredUserId(), AuditModule.Read, ct);

        var (normalizedFrom, normalizedTo) = AuditQueryFilter.ValidateAndNormalizeRange(
            fromUtc, toUtc, _timeProvider.GetUtcNow().UtcDateTime);

        var (p, ps) = PaginationHelper.Normalize(page, pageSize);
        var query = _dbContext.LoginLogs.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(userName))
        {
            var raw = userName.Trim();
            if (_dbContext.Database.IsRelational())
            {
                var pattern = SearchPattern.ContainsLiteral(raw);
                query = query.Where(x => EF.Functions.ILike(x.UserName, pattern, "!")
                    || (x.DisplayName != null && EF.Functions.ILike(x.DisplayName, pattern, "!")));
            }
            else
            {
                query = query.Where(x => x.UserName.Contains(raw, StringComparison.OrdinalIgnoreCase)
                    || (x.DisplayName != null && x.DisplayName.Contains(raw, StringComparison.OrdinalIgnoreCase)));
            }
        }

        if (userId.HasValue)
        {
            query = query.Where(x => x.UserId == userId.Value);
        }

        if (!string.IsNullOrWhiteSpace(eventType))
        {
            var trimmed = eventType.Trim();
            if (!AllowedEventTypes.Contains(trimmed))
            {
                throw ApiException.BadRequest("LOGIN_LOG_INVALID_EVENT_TYPE", "无效的登录日志事件类型");
            }
            var canonical = AllowedEventTypes.First(e => string.Equals(e, trimmed, StringComparison.OrdinalIgnoreCase));
            query = query.Where(x => x.EventType == canonical);
        }

        if (!string.IsNullOrWhiteSpace(clientIp))
        {
            var ip = clientIp.Trim();
            query = query.Where(x => x.ClientIp != null && x.ClientIp.StartsWith(ip));
        }

        if (normalizedFrom.HasValue)
        {
            query = query.Where(x => x.CreatedAtUtc >= normalizedFrom.Value);
        }

        if (normalizedTo.HasValue)
        {
            query = query.Where(x => x.CreatedAtUtc <= normalizedTo.Value);
        }

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Skip((p - 1) * ps)
            .Take(ps)
            .Select(x => new LoginLogDto(
                x.Id,
                x.UserId,
                x.UserName,
                x.DisplayName,
                x.EventType,
                x.FailureCode,
                x.ClientIp,
                x.Browser,
                x.OperatingSystem,
                x.SessionId,
                x.TraceId,
                x.CreatedAtUtc))
            .ToListAsync(ct);

        return Ok(new PagedResult<LoginLogDto>(items, p, ps, total));
    }

    [HttpGet("login-logs/summary")]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<LoginLogSummaryDto>> GetSummary(CancellationToken ct)
    {
        await _authScope.RequirePermissionAndScopeAsync(User.GetRequiredUserId(), AuditModule.Read, ct);

        var sinceUtc = _timeProvider.GetUtcNow().UtcDateTime.AddHours(-24);
        var recent = await _dbContext.LoginLogs
            .AsNoTracking()
            .Where(x => x.CreatedAtUtc >= sinceUtc)
            .Select(x => new { x.EventType, x.ClientIp, x.UserName })
            .ToListAsync(ct);

        var successCount = recent.Count(x => x.EventType == LoginEventTypes.LoginSuccess);
        var failureCount = recent.Count(x => x.EventType == LoginEventTypes.LoginFailure);
        var lockedCount = recent.Count(x => x.EventType == LoginEventTypes.AccountLocked);

        var failedEntries = recent
            .Where(x => x.EventType is LoginEventTypes.LoginFailure or LoginEventTypes.AccountLocked)
            .ToList();

        var topFailedIps = failedEntries
            .Where(x => !string.IsNullOrWhiteSpace(x.ClientIp))
            .GroupBy(x => x.ClientIp!, StringComparer.OrdinalIgnoreCase)
            .Select(g => new LoginLogTopItemDto(g.Key, g.Count()))
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.Key, StringComparer.Ordinal)
            .Take(5)
            .ToList();

        var uniqueFailedIpCount = failedEntries
            .Where(x => !string.IsNullOrWhiteSpace(x.ClientIp))
            .Select(x => x.ClientIp!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();

        var topFailedUsers = failedEntries
            .Where(x => !string.IsNullOrWhiteSpace(x.UserName))
            .GroupBy(x => x.UserName, StringComparer.OrdinalIgnoreCase)
            .Select(g => new LoginLogTopItemDto(g.Key, g.Count()))
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.Key, StringComparer.Ordinal)
            .Take(5)
            .ToList();

        return Ok(new LoginLogSummaryDto(
            successCount,
            failureCount,
            lockedCount,
            uniqueFailedIpCount,
            topFailedIps,
            topFailedUsers));
    }

    [HttpGet("me/login-logs")]
    public async Task<ActionResult<PagedResult<LoginLogDto>>> ListMine(
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        CancellationToken ct)
    {
        var currentUserId = User.GetRequiredUserId();
        var (p, ps) = PaginationHelper.Normalize(page, pageSize);
        var sinceUtc = _timeProvider.GetUtcNow().UtcDateTime.AddDays(-90);

        var query = _dbContext.LoginLogs
            .AsNoTracking()
            .Where(x => x.UserId == currentUserId && x.CreatedAtUtc >= sinceUtc);

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Skip((p - 1) * ps)
            .Take(ps)
            .Select(x => new LoginLogDto(
                x.Id,
                x.UserId,
                x.UserName,
                x.DisplayName,
                x.EventType,
                x.FailureCode,
                x.ClientIp,
                x.Browser,
                x.OperatingSystem,
                x.SessionId,
                x.TraceId,
                x.CreatedAtUtc))
            .ToListAsync(ct);

        return Ok(new PagedResult<LoginLogDto>(items, p, ps, total));
    }
}
