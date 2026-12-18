using EnterpriseAdmin.Api.Common.Caching;
using EnterpriseAdmin.Api.Common.Realtime;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Organization.Contracts;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Auth.Services;

/// <summary>
/// Revokes all active sessions for a disabled user atomically within the user deactivation transaction,
/// clears the session cache tag, and notifies connected clients via SignalR.
/// </summary>
public sealed class UserSessionDeactivationHook : IUserDeactivationHook
{
    private readonly AppDbContext _dbContext;
    private readonly IAppCache? _cache;
    private readonly IRealtimePublisher _realtime;

    public UserSessionDeactivationHook(
        AppDbContext dbContext,
        IAppCache? cache = null,
        IRealtimePublisher? realtime = null)
    {
        _dbContext = dbContext;
        _cache = cache;
        _realtime = realtime ?? NullRealtimePublisher.Instance;
    }

    public async Task OnUserDisabledAsync(
        Guid targetUserId,
        Guid actorId,
        string actorName,
        string traceId,
        DateTime utcNow,
        CancellationToken ct)
    {
        var activeSessions = await _dbContext.UserSessions
            .Where(s => s.UserId == targetUserId && s.RevokedAtUtc == null)
            .ToListAsync(ct);

        if (activeSessions.Count == 0)
        {
            return;
        }

        var sessionIds = new List<Guid>(activeSessions.Count);
        foreach (var session in activeSessions)
        {
            session.RevokedAtUtc = utcNow;
            session.RevokedByUserId = actorId;
            session.RevokeReason = "AccountDisabled";
            sessionIds.Add(session.Id);
        }

        if (_cache is not null)
        {
            await _cache.RemoveByTagAsync(UserSessionService.CacheRegionKey, UserSessionService.UserSessionsTag(targetUserId), ct);
        }

        await _realtime.PublishToUserAsync(
            targetUserId,
            RealtimeChannels.Sessions,
            "revoked",
            new { sessionIds, reason = "AccountDisabled" },
            ct);
    }
}
