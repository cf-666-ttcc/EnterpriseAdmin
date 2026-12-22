using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Logging.Api;
using EnterpriseAdmin.Api.Modules.Logging.Contracts;
using EnterpriseAdmin.Api.Modules.Logging.Infrastructure.Categories;
using EnterpriseAdmin.Api.Modules.Logging.Infrastructure.Partitioning;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Logging.Infrastructure.Queries;

/// <summary>
/// Read-only query service for all 9 partitioned logging categories,
/// plus personal auth history and operation log CSV streaming export.
/// </summary>
public sealed class LogQueries(
    AppDbContext db,
    IAuthorizationScopeService authScope) : ILoginHistoryReader, IOperationLogExportReader
{
    public async Task<PagedResult<AccessLogDto>> ListAccessLogsAsync(
        Guid actorId, AccessLogListRequest req, CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(actorId, LoggingModule.Read), ct);
        var (page, size) = PaginationHelper.Normalize(req.Page, req.PageSize);

        var q = db.AccessLogs.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(req.Method))
        {
            var method = req.Method.Trim().ToUpperInvariant();
            q = q.Where(x => x.HttpMethod == method);
        }
        if (!string.IsNullOrWhiteSpace(req.Path))
        {
            var pattern = SearchPattern.ContainsLiteral(req.Path.Trim());
            q = q.Where(x => EF.Functions.Like(x.RequestPath, pattern, "!"));
        }
        if (req.StatusCode.HasValue) q = q.Where(x => x.StatusCode == req.StatusCode.Value);
        if (req.IsSlow.HasValue) q = q.Where(x => x.IsSlow == req.IsSlow.Value);
        if (req.ActorId.HasValue) q = q.Where(x => x.ActorId == req.ActorId.Value);
        if (req.SessionId.HasValue) q = q.Where(x => x.SessionId == req.SessionId.Value);
        if (!string.IsNullOrWhiteSpace(req.ClientIp)) q = q.Where(x => x.ClientIp == req.ClientIp.Trim());
        if (!string.IsNullOrWhiteSpace(req.TraceId)) q = q.Where(x => x.TraceId == req.TraceId.Trim());
        if (req.FromUtc.HasValue) q = q.Where(x => x.CreatedAtUtc >= req.FromUtc.Value);
        if (req.ToUtc.HasValue) q = q.Where(x => x.CreatedAtUtc <= req.ToUtc.Value);

        var window = await PaginationHelper.WindowAsync(q, page, size, req.Cursor, ct);
        var items = await window.Query.Select(x => new AccessLogDto(
            x.Id, x.TraceId, x.SpanId, x.HttpMethod, x.RequestPath, x.RouteTemplate, x.QueryString,
            x.StatusCode, x.DurationMs, x.IsSlow, x.RequestBytes, x.ResponseBytes, x.Referer,
            x.ActorId, x.ActorName, x.SessionId, x.ClientIp, x.IpLocation,
            x.UserAgent, x.Browser, x.OperatingSystem, x.DeviceType, x.CreatedAtUtc
        )).ToListAsync(ct);

        return window.Result(items, x => (x.CreatedAtUtc, x.Id));
    }

    public async Task<PagedResult<OperationLogDto>> ListOperationLogsAsync(
        Guid actorId, OperationLogListRequest req, CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(actorId, LoggingModule.Read), ct);
        var (page, size) = PaginationHelper.Normalize(req.Page, req.PageSize);

        var q = BuildOperationQuery(
            req.Action, req.ModuleKey, req.TraceId, req.ActorId, req.ActorName,
            req.ResourceType, req.ResourceId, req.Outcome, req.ClientIp, req.SessionId,
            req.FromUtc, req.ToUtc, req.Keyword);

        var window = await PaginationHelper.WindowAsync(q, page, size, req.Cursor, ct);
        var items = await window.Query.Select(x => new OperationLogDto(
            x.Id, x.TraceId, x.SpanId, x.Action, x.TitleKey, x.LocalizedTitle, x.ModuleKey,
            x.ResourceType, x.ResourceId, x.HttpMethod, x.RequestPath, x.StatusCode, x.DurationMs,
            x.Outcome, x.FailureCode, x.RequestSummary, x.ActorId, x.ActorName, x.SessionId,
            x.ClientIp, x.IpLocation, x.UserAgent, x.Browser, x.OperatingSystem, x.DeviceType, x.CreatedAtUtc
        )).ToListAsync(ct);

        return window.Result(items, x => (x.CreatedAtUtc, x.Id));
    }

    public async Task<IAsyncEnumerable<OperationLogExportRow>> StreamForExportAsync(
        Guid actorId,
        OperationLogExportFilters filters,
        int maxRows,
        CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(actorId, LoggingModule.Export), ct);
        var q = BuildOperationQuery(
            filters.Action, filters.ModuleKey, filters.TraceId, filters.ActorId, filters.ActorName,
            filters.ResourceType, filters.ResourceId, filters.Outcome, filters.ClientIp, null,
            filters.FromUtc, filters.ToUtc, null);

        return q
            .OrderByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Take(maxRows + 1)
            .Select(x => new OperationLogExportRow(
                x.Id, x.CreatedAtUtc, x.ActorName, x.LocalizedTitle, x.Action, x.ModuleKey,
                x.ResourceType, x.ResourceId, x.Outcome, x.StatusCode, x.DurationMs,
                x.ClientIp, x.IpLocation, x.Browser, x.OperatingSystem, x.DeviceType,
                x.TraceId, x.RequestSummary))
            .AsAsyncEnumerable();
    }

    private IQueryable<Domain.Entities.OperationLog> BuildOperationQuery(
        string? action, string? moduleKey, string? traceId, Guid? actorId, string? actorName,
        string? resourceType, string? resourceId, string? outcome, string? clientIp, Guid? sessionId,
        DateTime? fromUtc, DateTime? toUtc, string? keyword)
    {
        var q = db.OperationLogs.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(action))
        {
            var pattern = SearchPattern.ContainsLiteral(action.Trim());
            q = q.Where(x => EF.Functions.Like(x.Action, pattern, "!"));
        }
        if (!string.IsNullOrWhiteSpace(moduleKey)) q = q.Where(x => x.ModuleKey == moduleKey.Trim());
        if (!string.IsNullOrWhiteSpace(traceId)) q = q.Where(x => x.TraceId == traceId.Trim());
        if (actorId.HasValue) q = q.Where(x => x.ActorId == actorId.Value);
        if (!string.IsNullOrWhiteSpace(actorName))
        {
            var pattern = SearchPattern.ContainsLiteral(actorName.Trim());
            q = q.Where(x => x.ActorName != null && EF.Functions.Like(x.ActorName, pattern, "!"));
        }
        if (!string.IsNullOrWhiteSpace(resourceType)) q = q.Where(x => x.ResourceType == resourceType.Trim());
        if (!string.IsNullOrWhiteSpace(resourceId)) q = q.Where(x => x.ResourceId == resourceId.Trim());
        if (!string.IsNullOrWhiteSpace(outcome)) q = q.Where(x => x.Outcome == outcome.Trim());
        if (!string.IsNullOrWhiteSpace(clientIp)) q = q.Where(x => x.ClientIp == clientIp.Trim());
        if (sessionId.HasValue) q = q.Where(x => x.SessionId == sessionId.Value);
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var pattern = SearchPattern.ContainsLiteral(keyword.Trim());
            q = q.Where(x => EF.Functions.Like(x.LocalizedTitle, pattern, "!")
                          || EF.Functions.Like(x.Action, pattern, "!")
                          || EF.Functions.Like(x.RequestPath, pattern, "!"));
        }
        if (fromUtc.HasValue) q = q.Where(x => x.CreatedAtUtc >= fromUtc.Value);
        if (toUtc.HasValue) q = q.Where(x => x.CreatedAtUtc <= toUtc.Value);
        return q;
    }

    public async Task<PagedResult<AuthLogDto>> ListAuthLogsAsync(
        Guid actorId, AuthLogListRequest req, CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(actorId, LoggingModule.Read), ct);
        var (page, size) = PaginationHelper.Normalize(req.Page, req.PageSize);

        var q = db.AuthLogs.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(req.UserName))
        {
            var pattern = SearchPattern.ContainsLiteral(req.UserName.Trim());
            q = q.Where(x => EF.Functions.Like(x.UserName, pattern, "!")
                          || (x.DisplayName != null && EF.Functions.Like(x.DisplayName, pattern, "!")));
        }
        if (!string.IsNullOrWhiteSpace(req.EventType)) q = q.Where(x => x.EventType == req.EventType.Trim());
        if (req.IsSuccess.HasValue) q = q.Where(x => x.IsSuccess == req.IsSuccess.Value);
        if (req.ActorId.HasValue) q = q.Where(x => x.ActorId == req.ActorId.Value);
        if (req.SessionId.HasValue) q = q.Where(x => x.SessionId == req.SessionId.Value);
        if (!string.IsNullOrWhiteSpace(req.ClientIp)) q = q.Where(x => x.ClientIp == req.ClientIp.Trim());
        if (!string.IsNullOrWhiteSpace(req.TraceId)) q = q.Where(x => x.TraceId == req.TraceId.Trim());
        if (req.FromUtc.HasValue) q = q.Where(x => x.CreatedAtUtc >= req.FromUtc.Value);
        if (req.ToUtc.HasValue) q = q.Where(x => x.CreatedAtUtc <= req.ToUtc.Value);

        var window = await PaginationHelper.WindowAsync(q, page, size, req.Cursor, ct);
        var items = await window.Query.Select(x => new AuthLogDto(
            x.Id, x.TraceId, x.ActorId, x.UserName, x.DisplayName, x.EventType, x.IsSuccess,
            x.FailureCode, x.Reason, x.SessionId, x.ClientIp, x.IpLocation,
            x.UserAgent, x.Browser, x.OperatingSystem, x.DeviceType, x.CreatedAtUtc
        )).ToListAsync(ct);

        return window.Result(items, x => (x.CreatedAtUtc, x.Id));
    }

    public async Task<PagedResult<PersonalAuthHistoryItemDto>> ListMineAsync(
        Guid userId, int page, int pageSize, CancellationToken ct)
    {
        var (p, s) = PaginationHelper.Normalize(page, pageSize);
        var q = db.AuthLogs.AsNoTracking().Where(x => x.ActorId == userId);
        var total = await q.CountAsync(ct);
        var items = await q
            .OrderByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Skip((p - 1) * s)
            .Take(s)
            .Select(x => new PersonalAuthHistoryItemDto(
                x.Id, x.EventType, x.IsSuccess, x.FailureCode,
                x.ClientIp, x.IpLocation, x.Browser, x.OperatingSystem, x.DeviceType,
                x.SessionId, x.TraceId, x.CreatedAtUtc))
            .ToListAsync(ct);

        return new PagedResult<PersonalAuthHistoryItemDto>(items, p, s, total);
    }

    public async Task<PagedResult<ExceptionLogDto>> ListExceptionLogsAsync(
        Guid actorId, ExceptionLogListRequest req, CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(actorId, LoggingModule.Read), ct);
        var (page, size) = PaginationHelper.Normalize(req.Page, req.PageSize);

        var q = db.ExceptionLogs.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(req.Source)) q = q.Where(x => x.Source == req.Source.Trim());
        if (!string.IsNullOrWhiteSpace(req.Severity)) q = q.Where(x => x.Severity == req.Severity.Trim());
        if (!string.IsNullOrWhiteSpace(req.ExceptionType))
        {
            var pattern = SearchPattern.ContainsLiteral(req.ExceptionType.Trim());
            q = q.Where(x => EF.Functions.Like(x.ExceptionType, pattern, "!"));
        }
        if (!string.IsNullOrWhiteSpace(req.Keyword))
        {
            var pattern = SearchPattern.ContainsLiteral(req.Keyword.Trim());
            q = q.Where(x => EF.Functions.Like(x.Message, pattern, "!") || EF.Functions.Like(x.ExceptionType, pattern, "!"));
        }
        if (!string.IsNullOrWhiteSpace(req.TraceId)) q = q.Where(x => x.TraceId == req.TraceId.Trim());
        if (req.ActorId.HasValue) q = q.Where(x => x.ActorId == req.ActorId.Value);
        if (!string.IsNullOrWhiteSpace(req.ClientIp)) q = q.Where(x => x.ClientIp == req.ClientIp.Trim());
        if (req.FromUtc.HasValue) q = q.Where(x => x.CreatedAtUtc >= req.FromUtc.Value);
        if (req.ToUtc.HasValue) q = q.Where(x => x.CreatedAtUtc <= req.ToUtc.Value);

        var window = await PaginationHelper.WindowAsync(q, page, size, req.Cursor, ct);
        var items = await window.Query.Select(x => new ExceptionLogDto(
            x.Id, x.TraceId, x.SpanId, x.Source, x.Severity, x.HttpMethod, x.RequestPath, x.QueryString,
            x.StatusCode, x.ErrorCode, x.ExceptionType, x.Message, x.StackTrace,
            x.ActorId, x.ActorName, x.SessionId, x.ClientIp, x.IpLocation, x.UserAgent, x.CreatedAtUtc
        )).ToListAsync(ct);

        return window.Result(items, x => (x.CreatedAtUtc, x.Id));
    }

    public async Task<PagedResult<DataChangeLogDto>> ListDataChangeLogsAsync(
        Guid actorId, DataChangeLogListRequest req, CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(actorId, LoggingModule.Read), ct);
        var (page, size) = PaginationHelper.Normalize(req.Page, req.PageSize);

        var q = db.DataChangeLogs.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(req.EntityType)) q = q.Where(x => x.EntityType == req.EntityType.Trim());
        if (!string.IsNullOrWhiteSpace(req.TableName)) q = q.Where(x => x.TableName == req.TableName.Trim());
        if (!string.IsNullOrWhiteSpace(req.EntityId)) q = q.Where(x => x.EntityId == req.EntityId.Trim());
        if (!string.IsNullOrWhiteSpace(req.Operation)) q = q.Where(x => x.Operation == req.Operation.Trim());
        if (!string.IsNullOrWhiteSpace(req.TraceId)) q = q.Where(x => x.TraceId == req.TraceId.Trim());
        if (req.ActorId.HasValue) q = q.Where(x => x.ActorId == req.ActorId.Value);
        if (!string.IsNullOrWhiteSpace(req.ClientIp)) q = q.Where(x => x.ClientIp == req.ClientIp.Trim());
        if (req.FromUtc.HasValue) q = q.Where(x => x.CreatedAtUtc >= req.FromUtc.Value);
        if (req.ToUtc.HasValue) q = q.Where(x => x.CreatedAtUtc <= req.ToUtc.Value);

        var window = await PaginationHelper.WindowAsync(q, page, size, req.Cursor, ct);
        var items = await window.Query.Select(x => new DataChangeLogDto(
            x.Id, x.TraceId, x.EntityType, x.TableName, x.EntityId, x.Operation,
            x.ChangedFieldCount, x.SummaryJson, x.ActorId, x.ActorName, x.SessionId, x.ClientIp, x.CreatedAtUtc
        )).ToListAsync(ct);

        return window.Result(items, x => (x.CreatedAtUtc, x.Id));
    }

    public async Task<PagedResult<FieldChangeLogDto>> ListFieldChangeLogsAsync(
        Guid actorId, FieldChangeLogListRequest req, CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(actorId, LoggingModule.Read), ct);
        var (page, size) = PaginationHelper.Normalize(req.Page, req.PageSize);

        var q = db.FieldChangeLogs.AsNoTracking().AsQueryable();
        if (req.ChangeLogId.HasValue) q = q.Where(x => x.ChangeLogId == req.ChangeLogId.Value);
        if (!string.IsNullOrWhiteSpace(req.EntityType)) q = q.Where(x => x.EntityType == req.EntityType.Trim());
        if (!string.IsNullOrWhiteSpace(req.EntityId)) q = q.Where(x => x.EntityId == req.EntityId.Trim());
        if (!string.IsNullOrWhiteSpace(req.FieldName))
        {
            var pattern = SearchPattern.ContainsLiteral(req.FieldName.Trim());
            q = q.Where(x => EF.Functions.Like(x.FieldName, pattern, "!"));
        }
        if (!string.IsNullOrWhiteSpace(req.Operation)) q = q.Where(x => x.Operation == req.Operation.Trim());
        if (!string.IsNullOrWhiteSpace(req.TraceId)) q = q.Where(x => x.TraceId == req.TraceId.Trim());
        if (req.ActorId.HasValue) q = q.Where(x => x.ActorId == req.ActorId.Value);
        if (req.FromUtc.HasValue) q = q.Where(x => x.CreatedAtUtc >= req.FromUtc.Value);
        if (req.ToUtc.HasValue) q = q.Where(x => x.CreatedAtUtc <= req.ToUtc.Value);

        var window = await PaginationHelper.WindowAsync(q, page, size, req.Cursor, ct);
        var items = await window.Query.Select(x => new FieldChangeLogDto(
            x.Id, x.ChangeLogId, x.TraceId, x.EntityType, x.TableName, x.EntityId, x.Operation,
            x.FieldName, x.FieldDisplayName, x.BeforeValue, x.AfterValue,
            x.ActorId, x.ActorName, x.SessionId, x.ClientIp, x.CreatedAtUtc
        )).ToListAsync(ct);

        return window.Result(items, x => (x.CreatedAtUtc, x.Id));
    }

    public async Task<PagedResult<PermissionChangeLogDto>> ListPermissionChangeLogsAsync(
        Guid actorId, PermissionChangeLogListRequest req, CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(actorId, LoggingModule.Read), ct);
        var (page, size) = PaginationHelper.Normalize(req.Page, req.PageSize);

        var q = db.PermissionChangeLogs.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(req.ChangeCategory)) q = q.Where(x => x.ChangeCategory == req.ChangeCategory.Trim());
        if (!string.IsNullOrWhiteSpace(req.Operation)) q = q.Where(x => x.Operation == req.Operation.Trim());
        if (!string.IsNullOrWhiteSpace(req.TargetType)) q = q.Where(x => x.TargetType == req.TargetType.Trim());
        if (!string.IsNullOrWhiteSpace(req.TargetId)) q = q.Where(x => x.TargetId == req.TargetId.Trim());
        if (!string.IsNullOrWhiteSpace(req.PermissionCode))
        {
            var pattern = SearchPattern.ContainsLiteral(req.PermissionCode.Trim());
            q = q.Where(x => x.PermissionCode != null && EF.Functions.Like(x.PermissionCode, pattern, "!"));
        }
        if (!string.IsNullOrWhiteSpace(req.TraceId)) q = q.Where(x => x.TraceId == req.TraceId.Trim());
        if (req.ActorId.HasValue) q = q.Where(x => x.ActorId == req.ActorId.Value);
        if (req.FromUtc.HasValue) q = q.Where(x => x.CreatedAtUtc >= req.FromUtc.Value);
        if (req.ToUtc.HasValue) q = q.Where(x => x.CreatedAtUtc <= req.ToUtc.Value);

        var window = await PaginationHelper.WindowAsync(q, page, size, req.Cursor, ct);
        var items = await window.Query.Select(x => new PermissionChangeLogDto(
            x.Id, x.TraceId, x.ChangeCategory, x.Operation, x.TargetType, x.TargetId, x.TargetName,
            x.PermissionCode, x.ScopeBefore, x.ScopeAfter, x.BeforeJson, x.AfterJson,
            x.ActorId, x.ActorName, x.SessionId, x.ClientIp, x.CreatedAtUtc
        )).ToListAsync(ct);

        return window.Result(items, x => (x.CreatedAtUtc, x.Id));
    }

    public async Task<PagedResult<PolicyHitLogDto>> ListPolicyHitLogsAsync(
        Guid actorId, PolicyHitLogListRequest req, CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(actorId, LoggingModule.Read), ct);
        var (page, size) = PaginationHelper.Normalize(req.Page, req.PageSize);

        var q = db.PolicyHitLogs.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(req.PolicyType)) q = q.Where(x => x.PolicyType == req.PolicyType.Trim());
        if (!string.IsNullOrWhiteSpace(req.Decision)) q = q.Where(x => x.Decision == req.Decision.Trim());
        if (!string.IsNullOrWhiteSpace(req.DataScopeType)) q = q.Where(x => x.DataScopeType == req.DataScopeType.Trim());
        if (!string.IsNullOrWhiteSpace(req.PolicyName))
        {
            var pattern = SearchPattern.ContainsLiteral(req.PolicyName.Trim());
            q = q.Where(x => EF.Functions.Like(x.PolicyName, pattern, "!"));
        }
        if (!string.IsNullOrWhiteSpace(req.TraceId)) q = q.Where(x => x.TraceId == req.TraceId.Trim());
        if (req.ActorId.HasValue) q = q.Where(x => x.ActorId == req.ActorId.Value);
        if (!string.IsNullOrWhiteSpace(req.ClientIp)) q = q.Where(x => x.ClientIp == req.ClientIp.Trim());
        if (req.FromUtc.HasValue) q = q.Where(x => x.CreatedAtUtc >= req.FromUtc.Value);
        if (req.ToUtc.HasValue) q = q.Where(x => x.CreatedAtUtc <= req.ToUtc.Value);

        var window = await PaginationHelper.WindowAsync(q, page, size, req.Cursor, ct);
        var items = await window.Query.Select(x => new PolicyHitLogDto(
            x.Id, x.TraceId, x.PolicyType, x.PolicyName, x.RequiredPermissions, x.MatchedPermission,
            x.DataScopeType, x.AllowedDepartmentCount, x.IncludeSelf, x.Decision, x.DenyReasonCode,
            x.HttpMethod, x.RequestPath, x.ResourceType, x.ResourceId,
            x.ActorId, x.ActorName, x.SessionId, x.ClientIp, x.CreatedAtUtc
        )).ToListAsync(ct);

        return window.Result(items, x => (x.CreatedAtUtc, x.Id));
    }

    public async Task<PagedResult<OutboundHttpLogDto>> ListOutboundHttpLogsAsync(
        Guid actorId, OutboundHttpLogListRequest req, CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(actorId, LoggingModule.Read), ct);
        var (page, size) = PaginationHelper.Normalize(req.Page, req.PageSize);

        var q = db.OutboundHttpLogs.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(req.ClientName)) q = q.Where(x => x.ClientName == req.ClientName.Trim());
        if (!string.IsNullOrWhiteSpace(req.TargetHost))
        {
            var pattern = SearchPattern.ContainsLiteral(req.TargetHost.Trim());
            q = q.Where(x => EF.Functions.Like(x.TargetHost, pattern, "!"));
        }
        if (req.StatusCode.HasValue) q = q.Where(x => x.StatusCode == req.StatusCode.Value);
        if (req.IsSuccess.HasValue) q = q.Where(x => x.IsSuccess == req.IsSuccess.Value);
        if (!string.IsNullOrWhiteSpace(req.TraceId)) q = q.Where(x => x.TraceId == req.TraceId.Trim());
        if (req.ActorId.HasValue) q = q.Where(x => x.ActorId == req.ActorId.Value);
        if (req.FromUtc.HasValue) q = q.Where(x => x.CreatedAtUtc >= req.FromUtc.Value);
        if (req.ToUtc.HasValue) q = q.Where(x => x.CreatedAtUtc <= req.ToUtc.Value);

        var window = await PaginationHelper.WindowAsync(q, page, size, req.Cursor, ct);
        var items = await window.Query.Select(x => new OutboundHttpLogDto(
            x.Id, x.TraceId, x.SpanId, x.ClientName, x.HttpMethod, x.TargetUrl, x.TargetHost,
            x.StatusCode, x.IsSuccess, x.DurationMs,
            x.RequestHeadersSummary, x.RequestBodySummary, x.ResponseBodySummary,
            x.ErrorType, x.ErrorMessage, x.ActorId, x.ActorName, x.SessionId, x.ClientIp, x.CreatedAtUtc
        )).ToListAsync(ct);

        return window.Result(items, x => (x.CreatedAtUtc, x.Id));
    }

    public async Task<PagedResult<SystemEventLogDto>> ListSystemEventLogsAsync(
        Guid actorId, SystemEventLogListRequest req, CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(actorId, LoggingModule.Read), ct);
        var (page, size) = PaginationHelper.Normalize(req.Page, req.PageSize);

        var q = db.SystemEventLogs.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(req.EventCategory)) q = q.Where(x => x.EventCategory == req.EventCategory.Trim());
        if (!string.IsNullOrWhiteSpace(req.EventName))
        {
            var pattern = SearchPattern.ContainsLiteral(req.EventName.Trim());
            q = q.Where(x => EF.Functions.Like(x.EventName, pattern, "!"));
        }
        if (!string.IsNullOrWhiteSpace(req.Direction)) q = q.Where(x => x.Direction == req.Direction.Trim());
        if (!string.IsNullOrWhiteSpace(req.Status)) q = q.Where(x => x.Status == req.Status.Trim());
        if (!string.IsNullOrWhiteSpace(req.Keyword))
        {
            var pattern = SearchPattern.ContainsLiteral(req.Keyword.Trim());
            q = q.Where(x => EF.Functions.Like(x.EventName, pattern, "!")
                          || (x.Target != null && EF.Functions.Like(x.Target, pattern, "!"))
                          || (x.Summary != null && EF.Functions.Like(x.Summary, pattern, "!"))
                          || (x.ErrorMessage != null && EF.Functions.Like(x.ErrorMessage, pattern, "!")));
        }
        if (!string.IsNullOrWhiteSpace(req.TraceId)) q = q.Where(x => x.TraceId == req.TraceId.Trim());
        if (req.ActorId.HasValue) q = q.Where(x => x.ActorId == req.ActorId.Value);
        if (req.FromUtc.HasValue) q = q.Where(x => x.CreatedAtUtc >= req.FromUtc.Value);
        if (req.ToUtc.HasValue) q = q.Where(x => x.CreatedAtUtc <= req.ToUtc.Value);

        var window = await PaginationHelper.WindowAsync(q, page, size, req.Cursor, ct);
        var items = await window.Query.Select(x => new SystemEventLogDto(
            x.Id, x.TraceId, x.SpanId, x.EventCategory, x.EventName, x.Direction, x.Status,
            x.DurationMs, x.Target, x.Summary, x.ErrorCode, x.ErrorMessage,
            x.ActorId, x.ActorName, x.SessionId, x.ClientIp, x.CreatedAtUtc
        )).ToListAsync(ct);

        return window.Result(items, x => (x.CreatedAtUtc, x.Id));
    }
}

/// <summary>
/// Integrates all 9 monthly-partitioned log tables into System DataRetentionService.
/// Automatically ensures future monthly partitions before cleanup and uses DROP TABLE
/// for fully expired monthly partitions on PostgreSQL.
/// </summary>
public sealed class LoggingDataRetentionStore(
    AppDbContext db,
    IEnumerable<ILogCategoryHandler> handlers,
    LogPartitionManager partitionManager) : IDataRetentionStore
{
    public int Order => 10;

    public async Task<IReadOnlyList<DataRetentionTableSnapshot>> PreviewAsync(
        DataRetentionPolicySnapshot policy,
        DateTime evaluatedAtUtc,
        CancellationToken ct)
    {
        var list = new List<DataRetentionTableSnapshot>();
        foreach (var handler in handlers)
        {
            list.Add(await handler.PreviewRetentionAsync(db, policy, evaluatedAtUtc, ct));
        }
        return list;
    }

    public async Task<IReadOnlyDictionary<string, long>> CleanupAsync(
        DataRetentionPolicySnapshot policy,
        DateTime evaluatedAtUtc,
        int batchSize,
        int maxRowsPerTable,
        CancellationToken ct)
    {
        await partitionManager.EnsurePartitionsAsync(evaluatedAtUtc, ct);

        var results = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var handler in handlers)
        {
            var deleted = await handler.CleanupRetentionAsync(
                db, partitionManager, policy, evaluatedAtUtc, batchSize, maxRowsPerTable, ct);
            results[handler.TableName] = deleted;
        }
        return results;
    }
}
