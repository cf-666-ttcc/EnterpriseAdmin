using EnterpriseAdmin.Api.Common.Caching;
using EnterpriseAdmin.Api.Modules.Organization.Contracts;

namespace EnterpriseAdmin.Api.Modules.Auth.Services;

/// <summary>Adapts Organization's session invalidation contract to the Auth-owned cache tags.</summary>
public sealed class UserSessionCacheInvalidator(IAppCache? cache = null) : IUserSessionCacheInvalidator
{
    public Task InvalidateUserAsync(Guid userId, CancellationToken ct) =>
        cache is null
            ? Task.CompletedTask
            : cache.RemoveByTagAsync(UserSessionService.CacheRegionKey, UserSessionService.UserSessionsTag(userId), ct).AsTask();
}
