using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Application;
using EnterpriseAdmin.Api.Modules.Audit.Dtos;
using EnterpriseAdmin.Api.Modules.Audit.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Audit.Persistence;

public sealed class EfLoginLogReader(AppDbContext db) : ILoginLogReader
{
    public async Task<PagedResult<LoginLogDto>> ListAsync(LoginLogReadQuery query, CancellationToken ct)
    {
        var logs = ApplyFilters(db.LoginLogs.AsNoTracking(), query);
        var total = await logs.CountAsync(ct);
        var items = await Project(logs
            .OrderByDescending(log => log.CreatedAtUtc)
            .ThenByDescending(log => log.Id))
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(ct);
        return new PagedResult<LoginLogDto>(items, query.Page, query.PageSize, total);
    }

    public async Task<IReadOnlyList<LoginLogDto>> ListRecentForSummaryAsync(DateTime sinceUtc, CancellationToken ct) =>
        await Project(db.LoginLogs.AsNoTracking().Where(log => log.CreatedAtUtc >= sinceUtc)).ToListAsync(ct);

    public async Task<PagedResult<LoginLogDto>> ListMineAsync(
        Guid userId,
        int page,
        int pageSize,
        DateTime sinceUtc,
        CancellationToken ct)
    {
        var logs = db.LoginLogs.AsNoTracking()
            .Where(log => log.UserId == userId && log.CreatedAtUtc >= sinceUtc);
        var total = await logs.CountAsync(ct);
        var items = await Project(logs
            .OrderByDescending(log => log.CreatedAtUtc)
            .ThenByDescending(log => log.Id))
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);
        return new PagedResult<LoginLogDto>(items, page, pageSize, total);
    }

    private static IQueryable<LoginLog> ApplyFilters(
        IQueryable<LoginLog> logs,
        LoginLogReadQuery query)
    {
        if (!string.IsNullOrWhiteSpace(query.UserName))
        {
            var pattern = SearchPattern.ContainsLiteral(query.UserName.Trim());
            logs = logs.Where(log => EF.Functions.ILike(log.UserName, pattern, "!")
                || (log.DisplayName != null && EF.Functions.ILike(log.DisplayName, pattern, "!")));
        }
        if (query.UserId.HasValue) logs = logs.Where(log => log.UserId == query.UserId.Value);
        if (query.EventType is not null) logs = logs.Where(log => log.EventType == query.EventType);
        if (!string.IsNullOrWhiteSpace(query.ClientIp))
        {
            var prefix = query.ClientIp.Trim();
            logs = logs.Where(log => log.ClientIp != null && log.ClientIp.StartsWith(prefix));
        }
        if (query.FromUtc.HasValue) logs = logs.Where(log => log.CreatedAtUtc >= query.FromUtc.Value);
        if (query.ToUtc.HasValue) logs = logs.Where(log => log.CreatedAtUtc <= query.ToUtc.Value);
        return logs;
    }

    private static IQueryable<LoginLogDto> Project(IQueryable<LoginLog> logs) =>
        logs.Select(log => new LoginLogDto(
            log.Id,
            log.UserId,
            log.UserName,
            log.DisplayName,
            log.EventType,
            log.FailureCode,
            log.ClientIp,
            log.Browser,
            log.OperatingSystem,
            log.SessionId,
            log.TraceId,
            log.CreatedAtUtc));
}
