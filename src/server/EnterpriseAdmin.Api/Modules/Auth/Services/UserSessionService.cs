using EnterpriseAdmin.Api.Common.Caching;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Realtime;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Contracts;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Auth.Dtos;
using EnterpriseAdmin.Api.Modules.Auth.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Auth.Services;

public sealed record CachedUserSession(
    Guid Id,
    Guid UserId,
    DateTime LastSeenAtUtc,
    string? LastSeenIp,
    DateTime ExpiresAtUtc,
    DateTime AbsoluteExpiresAtUtc,
    DateTime? RevokedAtUtc);

public sealed record SessionListQuery(
    int? Page,
    int? PageSize,
    string? Keyword,
    Guid? DepartmentId,
    Guid? UserId,
    string? ClientIp,
    bool IncludeRevoked = false);

public sealed class UserSessionService
{
    public const string CacheRegionKey = "auth.sessions";
    public const string AllTag = "auth:sessions";
    public static readonly TimeSpan LastSeenThrottle = TimeSpan.FromSeconds(60);

    private const string SystemAdminRoleName = "SystemAdmin";

    private readonly AppDbContext _dbContext;
    private readonly IAuthorizationScopeService _authScope;
    private readonly IAuditWriter _auditWriter;
    private readonly IAppCache? _cache;
    private readonly IRealtimePublisher _realtime;
    private readonly TimeProvider _timeProvider;
    private readonly ILoginLogWriter? _loginLogWriter;

    public UserSessionService(
        AppDbContext dbContext,
        IAuthorizationScopeService authScope,
        IAuditWriter auditWriter,
        IAppCache? cache = null,
        IRealtimePublisher? realtime = null,
        TimeProvider? timeProvider = null,
        ILoginLogWriter? loginLogWriter = null)
    {
        _dbContext = dbContext;
        _authScope = authScope;
        _auditWriter = auditWriter;
        _cache = cache;
        _realtime = realtime ?? NullRealtimePublisher.Instance;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _loginLogWriter = loginLogWriter;
    }

    public static string SessionTag(Guid sessionId) => $"auth:session:{sessionId:N}";
    public static string UserSessionsTag(Guid userId) => $"auth:sessions:user:{userId:N}";
    public static string SessionCacheKey(Guid sessionId) => $"auth:session:{sessionId:N}";

    public async Task<UserSession> CreateSessionAsync(
        Guid userId,
        string? clientIp,
        string? userAgent,
        TimeSpan idleTimeout,
        TimeSpan absoluteTimeout,
        CancellationToken ct)
    {
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var parsedUa = UserAgentParser.Parse(userAgent);
        var truncatedUa = string.IsNullOrWhiteSpace(userAgent)
            ? null
            : userAgent.Length <= 512 ? userAgent : userAgent[..512];
        var normalizedIp = string.IsNullOrWhiteSpace(clientIp)
            ? null
            : clientIp.Length <= 64 ? clientIp : clientIp[..64];

        var absoluteExpires = utcNow.Add(absoluteTimeout);
        var slidingExpires = utcNow.Add(idleTimeout);
        if (slidingExpires > absoluteExpires)
        {
            slidingExpires = absoluteExpires;
        }

        var session = new UserSession
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            ClientIp = normalizedIp,
            LastSeenIp = normalizedIp,
            UserAgent = truncatedUa,
            DeviceSummary = parsedUa.DeviceSummary,
            CreatedAtUtc = utcNow,
            LastSeenAtUtc = utcNow,
            ExpiresAtUtc = slidingExpires,
            AbsoluteExpiresAtUtc = absoluteExpires
        };

        _dbContext.UserSessions.Add(session);
        await _dbContext.SaveChangesAsync(ct);

        if (_cache is not null)
        {
            var snapshot = ToCached(session);
            await _cache.GetOrCreateAsync(
                CacheRegionKey,
                SessionCacheKey(session.Id),
                _ => ValueTask.FromResult<CachedUserSession?>(snapshot),
                tags: [AllTag, SessionTag(session.Id), UserSessionsTag(userId)],
                ct: ct);
        }

        return session;
    }

    public async Task<bool> ValidateAndTouchAsync(
        Guid sessionId,
        Guid userId,
        string? clientIp,
        TimeSpan idleTimeout,
        CancellationToken ct)
    {
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var cached = await GetCachedSessionAsync(sessionId, userId, ct);
        if (cached is null
            || cached.UserId != userId
            || cached.RevokedAtUtc.HasValue
            || nowUtc > cached.AbsoluteExpiresAtUtc
            || nowUtc > cached.ExpiresAtUtc)
        {
            return false;
        }

        if (nowUtc - cached.LastSeenAtUtc >= LastSeenThrottle)
        {
            var nextExpires = nowUtc.Add(idleTimeout);
            if (nextExpires > cached.AbsoluteExpiresAtUtc)
            {
                nextExpires = cached.AbsoluteExpiresAtUtc;
            }
            var normalizedIp = string.IsNullOrWhiteSpace(clientIp)
                ? cached.LastSeenIp
                : clientIp.Length <= 64 ? clientIp : clientIp[..64];

            if (_dbContext.Database.IsRelational())
            {
                await _dbContext.UserSessions
                    .Where(s => s.Id == sessionId && s.RevokedAtUtc == null)
                    .ExecuteUpdateAsync(
                        setters => setters
                            .SetProperty(s => s.LastSeenAtUtc, nowUtc)
                            .SetProperty(s => s.LastSeenIp, normalizedIp)
                            .SetProperty(s => s.ExpiresAtUtc, nextExpires),
                        ct);
            }
            else
            {
                var entity = await _dbContext.UserSessions.FirstOrDefaultAsync(s => s.Id == sessionId && s.RevokedAtUtc == null, ct);
                if (entity is not null)
                {
                    entity.LastSeenAtUtc = nowUtc;
                    entity.LastSeenIp = normalizedIp;
                    entity.ExpiresAtUtc = nextExpires;
                    await _dbContext.SaveChangesAsync(ct);
                }
            }

            if (_cache is not null)
            {
                await _cache.RemoveAsync(CacheRegionKey, SessionCacheKey(sessionId), ct);
                var updated = cached with
                {
                    LastSeenAtUtc = nowUtc,
                    LastSeenIp = normalizedIp,
                    ExpiresAtUtc = nextExpires
                };
                await _cache.GetOrCreateAsync(
                    CacheRegionKey,
                    SessionCacheKey(sessionId),
                    _ => ValueTask.FromResult<CachedUserSession?>(updated),
                    tags: [AllTag, SessionTag(sessionId), UserSessionsTag(userId)],
                    ct: ct);
            }
        }

        return true;
    }

    public async Task<int> RevokeUserSessionsAsync(
        Guid userId,
        Guid? revokedByUserId,
        string reason,
        Guid? excludeSessionId = null,
        bool publishRealtime = true,
        CancellationToken ct = default)
    {
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var query = _dbContext.UserSessions.Where(s => s.UserId == userId && s.RevokedAtUtc == null);
        if (excludeSessionId.HasValue)
        {
            query = query.Where(s => s.Id != excludeSessionId.Value);
        }

        var active = await query.ToListAsync(ct);
        if (active.Count == 0)
        {
            return 0;
        }

        var revokedIds = new List<Guid>(active.Count);
        foreach (var s in active)
        {
            s.RevokedAtUtc = utcNow;
            s.RevokedByUserId = revokedByUserId;
            s.RevokeReason = reason;
            revokedIds.Add(s.Id);
        }

        await _dbContext.SaveChangesAsync(ct);
        await InvalidateSessionsAsync(userId, revokedIds, ct);

        if (publishRealtime)
        {
            await _realtime.PublishToUserAsync(
                userId,
                RealtimeChannels.Sessions,
                "revoked",
                new { sessionIds = revokedIds, reason },
                ct);
        }

        return revokedIds.Count;
    }

    public async Task<PagedResult<UserSessionDto>> ListAdminSessionsAsync(
        Guid currentUserId,
        SessionListQuery filter,
        Guid? currentSessionId,
        CancellationToken ct)
    {
        var scope = await _authScope.RequirePermissionAndScopeAsync(
            new PermissionScopeQuery(currentUserId, SystemModule.SessionsRead), ct);
        var (p, ps) = PaginationHelper.Normalize(filter.Page, filter.PageSize);
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;

        var scopedUsers = _authScope.ApplyUserScope(
            _dbContext.Users.AsNoTracking(), currentUserId, scope, user => user.Id, user => user.DepartmentId);
        var query =
            from s in _dbContext.UserSessions.AsNoTracking()
            join u in scopedUsers on s.UserId equals u.Id
            select new
            {
                Session = s,
                UserName = u.UserName ?? string.Empty,
                u.DisplayName,
                u.DepartmentId,
                DepartmentName = u.Department != null ? u.Department.Name : null
            };

        if (!filter.IncludeRevoked)
        {
            query = query.Where(x =>
                x.Session.RevokedAtUtc == null
                && x.Session.ExpiresAtUtc > nowUtc
                && x.Session.AbsoluteExpiresAtUtc > nowUtc);
        }

        if (filter.DepartmentId.HasValue)
        {
            query = query.Where(x => x.DepartmentId == filter.DepartmentId.Value);
        }

        if (filter.UserId.HasValue)
        {
            query = query.Where(x => x.Session.UserId == filter.UserId.Value);
        }

        if (!string.IsNullOrWhiteSpace(filter.ClientIp))
        {
            var ip = filter.ClientIp.Trim();
            query = query.Where(x =>
                (x.Session.ClientIp != null && x.Session.ClientIp.StartsWith(ip))
                || (x.Session.LastSeenIp != null && x.Session.LastSeenIp.StartsWith(ip)));
        }

        if (!string.IsNullOrWhiteSpace(filter.Keyword))
        {
            var kw = SearchPattern.ContainsLiteral(filter.Keyword.Trim());
            query = query.Where(x =>
                EF.Functions.ILike(x.UserName, kw, "!")
                || EF.Functions.ILike(x.DisplayName, kw, "!")
                || EF.Functions.ILike(x.Session.DeviceSummary, kw, "!"));
        }

        var total = await query.CountAsync(ct);
        var rows = await query
            .OrderByDescending(x => x.Session.LastSeenAtUtc)
            .ThenByDescending(x => x.Session.Id)
            .Skip((p - 1) * ps)
            .Take(ps)
            .ToListAsync(ct);

        var items = rows.Select(x => new UserSessionDto(
            x.Session.Id,
            x.Session.UserId,
            x.UserName,
            x.DisplayName,
            x.DepartmentId,
            x.DepartmentName,
            x.Session.ClientIp,
            x.Session.LastSeenIp,
            x.Session.DeviceSummary,
            x.Session.CreatedAtUtc,
            x.Session.LastSeenAtUtc,
            x.Session.ExpiresAtUtc,
            x.Session.AbsoluteExpiresAtUtc,
            x.Session.RevokedAtUtc,
            x.Session.RevokeReason,
            currentSessionId.HasValue && x.Session.Id == currentSessionId.Value)).ToList();

        return new PagedResult<UserSessionDto>(items, p, ps, total);
    }

    public async Task<SessionSummaryDto> GetAdminSummaryAsync(Guid currentUserId, CancellationToken ct)
    {
        var scope = await _authScope.RequirePermissionAndScopeAsync(
            new PermissionScopeQuery(currentUserId, SystemModule.SessionsRead), ct);
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;

        var scopedUsers = _authScope.ApplyUserScope(
            _dbContext.Users.AsNoTracking(), currentUserId, scope, user => user.Id, user => user.DepartmentId);
        var activeQuery =
            from s in _dbContext.UserSessions.AsNoTracking()
            join u in scopedUsers on s.UserId equals u.Id
            where s.RevokedAtUtc == null && s.ExpiresAtUtc > nowUtc && s.AbsoluteExpiresAtUtc > nowUtc
            select s.UserId;

        var activeSessionCount = await activeQuery.CountAsync(ct);
        var activeUserCount = await activeQuery.Distinct().CountAsync(ct);
        return new SessionSummaryDto(activeSessionCount, activeUserCount);
    }

    public async Task AdminRevokeSessionAsync(
        Guid currentUserId,
        Guid sessionId,
        Guid? currentSessionId,
        string traceId,
        CancellationToken ct)
    {
        var (actor, manageScope) = await _authScope.RequirePermissionWithContextAsync(
            new PermissionScopeQuery(currentUserId, SystemModule.SessionsManage), ct);

        if (currentSessionId.HasValue && sessionId == currentSessionId.Value)
        {
            throw ApiException.BadRequest("CANNOT_REVOKE_CURRENT_SESSION", "不能通过此操作下线当前正在使用的会话，请使用退出登录");
        }

        var row = await _dbContext.UserSessions
            .Include(s => s.User)
            .FirstOrDefaultAsync(s => s.Id == sessionId, ct);

        if (row?.User is null || !manageScope.CanAccess(currentUserId, row.UserId, row.User.DepartmentId ?? Guid.Empty))
        {
            throw ApiException.NotFound("SESSION_NOT_FOUND", "会话不存在或无权访问");
        }

        await EnsureCanKickTargetUserAsync(actor.Roles, row.UserId, ct);

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        if (!row.RevokedAtUtc.HasValue)
        {
            row.RevokedAtUtc = utcNow;
            row.RevokedByUserId = currentUserId;
            row.RevokeReason = "AdminRevoked";
        }

        _auditWriter.Stage(new AuditEventCommand(
            currentUserId,
            actor.DisplayName,
            "sessions.revoke",
            "UserSession",
            row.Id.ToString(),
            "Success",
            traceId,
            new Dictionary<string, object?>
            {
                ["sessionId"] = row.Id,
                ["targetUserId"] = row.UserId,
                ["revokeReason"] = "AdminRevoked"
            }));
        await _dbContext.SaveChangesAsync(ct);

        await InvalidateSessionsAsync(row.UserId, [row.Id], ct);
        if (_loginLogWriter is not null)
        {
            await _loginLogWriter.WriteAsync(
                row.UserId,
                row.User.UserName ?? string.Empty,
                row.User.DisplayName,
                LoginEventTypes.SessionRevoked,
                "AdminRevoked",
                row.LastSeenIp ?? row.ClientIp,
                row.UserAgent,
                row.Id,
                traceId,
                ct);
        }
        await _realtime.PublishToUserAsync(
            row.UserId,
            RealtimeChannels.Sessions,
            "revoked",
            new { sessionIds = new[] { row.Id }, reason = "AdminRevoked" },
            ct);
    }

    public async Task<RevokeSessionsResultDto> AdminRevokeUserSessionsAsync(
        Guid currentUserId,
        Guid targetUserId,
        Guid? currentSessionId,
        string traceId,
        CancellationToken ct)
    {
        var (actor, manageScope) = await _authScope.RequirePermissionWithContextAsync(
            new PermissionScopeQuery(currentUserId, SystemModule.SessionsManage), ct);

        var targetUser = await _dbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == targetUserId)
            .Select(u => new { u.Id, u.DepartmentId })
            .FirstOrDefaultAsync(ct);

        if (targetUser is null || !manageScope.CanAccess(currentUserId, targetUser.Id, targetUser.DepartmentId ?? Guid.Empty))
        {
            throw ApiException.NotFound("USER_NOT_FOUND", "用户不存在或无权访问");
        }

        await EnsureCanKickTargetUserAsync(actor.Roles, targetUserId, ct);

        var excludeSession = targetUserId == currentUserId ? currentSessionId : null;
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var query = _dbContext.UserSessions.Where(s => s.UserId == targetUserId && s.RevokedAtUtc == null);
        if (excludeSession.HasValue)
        {
            query = query.Where(s => s.Id != excludeSession.Value);
        }

        var active = await query.ToListAsync(ct);
        var revokedIds = new List<Guid>(active.Count);
        foreach (var s in active)
        {
            s.RevokedAtUtc = utcNow;
            s.RevokedByUserId = currentUserId;
            s.RevokeReason = "AdminRevoked";
            revokedIds.Add(s.Id);
        }

        _auditWriter.Stage(new AuditEventCommand(
            currentUserId,
            actor.DisplayName,
            "sessions.revoke_all",
            "User",
            targetUserId.ToString(),
            "Success",
            traceId,
            new Dictionary<string, object?>
            {
                ["targetUserId"] = targetUserId,
                ["revokedCount"] = revokedIds.Count,
                ["revokeReason"] = "AdminRevoked"
            }));
        await _dbContext.SaveChangesAsync(ct);

        if (revokedIds.Count > 0)
        {
            await InvalidateSessionsAsync(targetUserId, revokedIds, ct);
            await _realtime.PublishToUserAsync(
                targetUserId,
                RealtimeChannels.Sessions,
                "revoked",
                new { sessionIds = revokedIds, reason = "AdminRevoked" },
                ct);
        }

        return new RevokeSessionsResultDto(revokedIds.Count);
    }

    public async Task<IReadOnlyList<UserSessionDto>> ListMySessionsAsync(
        Guid currentUserId,
        Guid? currentSessionId,
        CancellationToken ct)
    {
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var rows = await (
            from s in _dbContext.UserSessions.AsNoTracking()
            join u in _dbContext.Users.AsNoTracking() on s.UserId equals u.Id
            where s.UserId == currentUserId
                && s.RevokedAtUtc == null
                && s.ExpiresAtUtc > nowUtc
                && s.AbsoluteExpiresAtUtc > nowUtc
            orderby s.LastSeenAtUtc descending, s.Id descending
            select new
            {
                Session = s,
                UserName = u.UserName ?? string.Empty,
                u.DisplayName,
                u.DepartmentId,
                DepartmentName = u.Department != null ? u.Department.Name : null
            }).ToListAsync(ct);

        return rows
            .Select(x => new UserSessionDto(
                x.Session.Id,
                x.Session.UserId,
                x.UserName,
                x.DisplayName,
                x.DepartmentId,
                x.DepartmentName,
                x.Session.ClientIp,
                x.Session.LastSeenIp,
                x.Session.DeviceSummary,
                x.Session.CreatedAtUtc,
                x.Session.LastSeenAtUtc,
                x.Session.ExpiresAtUtc,
                x.Session.AbsoluteExpiresAtUtc,
                x.Session.RevokedAtUtc,
                x.Session.RevokeReason,
                currentSessionId.HasValue && x.Session.Id == currentSessionId.Value))
            .OrderByDescending(x => x.IsCurrent)
            .ThenByDescending(x => x.LastSeenAtUtc)
            .ToList();
    }

    public async Task RevokeMySessionAsync(
        Guid currentUserId,
        Guid sessionId,
        Guid? currentSessionId,
        string traceId,
        CancellationToken ct)
    {
        if (currentSessionId.HasValue && sessionId == currentSessionId.Value)
        {
            throw ApiException.BadRequest("CANNOT_REVOKE_CURRENT_SESSION", "当前设备会话请使用退出登录");
        }

        var row = await _dbContext.UserSessions
            .FirstOrDefaultAsync(s => s.Id == sessionId && s.UserId == currentUserId, ct)
            ?? throw ApiException.NotFound("SESSION_NOT_FOUND", "会话不存在或无权访问");

        var actor = await _authScope.GetCurrentUserContextAsync(currentUserId, ct);
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        if (!row.RevokedAtUtc.HasValue)
        {
            row.RevokedAtUtc = utcNow;
            row.RevokedByUserId = currentUserId;
            row.RevokeReason = "SelfRevoked";
        }

        _auditWriter.Stage(new AuditEventCommand(
            currentUserId,
            actor.DisplayName,
            "sessions.self_revoke",
            "UserSession",
            row.Id.ToString(),
            "Success",
            traceId,
            new Dictionary<string, object?>
            {
                ["sessionId"] = row.Id,
                ["revokeReason"] = "SelfRevoked"
            }));
        await _dbContext.SaveChangesAsync(ct);

        await InvalidateSessionsAsync(currentUserId, [row.Id], ct);
        await _realtime.PublishToUserAsync(
            currentUserId,
            RealtimeChannels.Sessions,
            "revoked",
            new { sessionIds = new[] { row.Id }, reason = "SelfRevoked" },
            ct);
    }

    public async Task<RevokeSessionsResultDto> RevokeMyOtherSessionsAsync(
        Guid currentUserId,
        Guid? currentSessionId,
        string traceId,
        CancellationToken ct)
    {
        var actor = await _authScope.GetCurrentUserContextAsync(currentUserId, ct);
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var query = _dbContext.UserSessions.Where(s => s.UserId == currentUserId && s.RevokedAtUtc == null);
        if (currentSessionId.HasValue)
        {
            query = query.Where(s => s.Id != currentSessionId.Value);
        }

        var active = await query.ToListAsync(ct);
        var revokedIds = new List<Guid>(active.Count);
        foreach (var s in active)
        {
            s.RevokedAtUtc = utcNow;
            s.RevokedByUserId = currentUserId;
            s.RevokeReason = "SelfRevoked";
            revokedIds.Add(s.Id);
        }

        _auditWriter.Stage(new AuditEventCommand(
            currentUserId,
            actor.DisplayName,
            "sessions.self_revoke_others",
            "User",
            currentUserId.ToString(),
            "Success",
            traceId,
            new Dictionary<string, object?>
            {
                ["revokedCount"] = revokedIds.Count,
                ["revokeReason"] = "SelfRevoked"
            }));
        await _dbContext.SaveChangesAsync(ct);

        if (revokedIds.Count > 0)
        {
            await InvalidateSessionsAsync(currentUserId, revokedIds, ct);
            await _realtime.PublishToUserAsync(
                currentUserId,
                RealtimeChannels.Sessions,
                "revoked",
                new { sessionIds = revokedIds, reason = "SelfRevoked" },
                ct);
        }

        return new RevokeSessionsResultDto(revokedIds.Count);
    }

    public ValueTask InvalidateUserSessionsCacheAsync(Guid userId, CancellationToken ct = default) =>
        _cache is null
            ? ValueTask.CompletedTask
            : _cache.RemoveByTagAsync(CacheRegionKey, UserSessionsTag(userId), ct);

    private async Task InvalidateSessionsAsync(Guid userId, List<Guid> sessionIds, CancellationToken ct)
    {
        if (_cache is null)
        {
            return;
        }

        var tags = new List<string>(sessionIds.Count + 1);
        foreach (var id in sessionIds)
        {
            tags.Add(SessionTag(id));
        }
        if (sessionIds.Count > 1)
        {
            tags.Add(UserSessionsTag(userId));
        }

        await _cache.RemoveByTagsAsync(CacheRegionKey, tags, ct);
    }

    private async Task<CachedUserSession?> GetCachedSessionAsync(Guid sessionId, Guid userId, CancellationToken ct)
    {
        if (_cache is null)
        {
            return await LoadSessionSnapshotAsync(sessionId, ct);
        }

        return await _cache.GetOrCreateAsync(
            CacheRegionKey,
            SessionCacheKey(sessionId),
            token => new ValueTask<CachedUserSession?>(LoadSessionSnapshotAsync(sessionId, token)),
            tags: [AllTag, SessionTag(sessionId), UserSessionsTag(userId)],
            ct: ct);
    }

    private Task<CachedUserSession?> LoadSessionSnapshotAsync(Guid sessionId, CancellationToken ct) =>
        _dbContext.UserSessions
            .AsNoTracking()
            .Where(s => s.Id == sessionId)
            .Select(s => new CachedUserSession(
                s.Id,
                s.UserId,
                s.LastSeenAtUtc,
                s.LastSeenIp,
                s.ExpiresAtUtc,
                s.AbsoluteExpiresAtUtc,
                s.RevokedAtUtc))
            .FirstOrDefaultAsync(ct);

    private async Task EnsureCanKickTargetUserAsync(IReadOnlyList<string> actorRoles, Guid targetUserId, CancellationToken ct)
    {
        if (actorRoles.Contains(SystemAdminRoleName, StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        var normalizedSysAdmin = SystemAdminRoleName.ToUpperInvariant();
        var targetIsSysAdmin = await (
            from ur in _dbContext.UserRoles.AsNoTracking()
            join r in _dbContext.Roles.AsNoTracking() on ur.RoleId equals r.Id
            where ur.UserId == targetUserId && (r.NormalizedName == normalizedSysAdmin || r.Name == SystemAdminRoleName)
            select ur.UserId
        ).AnyAsync(ct);

        if (targetIsSysAdmin)
        {
            throw ApiException.Forbidden("SYSTEM_ADMIN_PROTECTED", "仅系统管理员可下线系统管理员的会话");
        }
    }

    private static CachedUserSession ToCached(UserSession session) =>
        new(
            session.Id,
            session.UserId,
            session.LastSeenAtUtc,
            session.LastSeenIp,
            session.ExpiresAtUtc,
            session.AbsoluteExpiresAtUtc,
            session.RevokedAtUtc);
}
