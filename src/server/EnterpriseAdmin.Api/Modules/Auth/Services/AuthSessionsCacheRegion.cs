using EnterpriseAdmin.Api.Common.Caching;
using Microsoft.Extensions.Caching.Hybrid;

namespace EnterpriseAdmin.Api.Modules.Auth.Services;

internal sealed class AuthSessionsCacheRegion : ICacheRegionRegistration
{
    public CacheRegionDescriptor Descriptor { get; } = new(
        Key: UserSessionService.CacheRegionKey,
        DisplayName: "在线会话状态",
        ModuleKey: "system",
        Tag: UserSessionService.AllTag,
        Description: "缓存活跃在线会话的有效态与最近活跃时间戳，支撑高频请求低开销校验与即时踢下线。",
        AutoInvalidationNote: "会话撤销、用户改密、重置密码、停用账号或登出时按会话或用户 Tag 精准失效。",
        SupportsTargetEviction: true,
        TargetKind: "user",
        TargetHint: "输入用户 ID（GUID）精准失效该用户的在线会话状态缓存",
        SupportsWarmup: false,
        SupportsPreview: false,
        EvictionWarning: "整域清理将使所有在线会话在下次请求时重新回源校验数据库。");

    public ValueTask EvictAllAsync(IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<HybridCache>().RemoveByTagAsync(UserSessionService.AllTag, ct);

    public async ValueTask<bool> EvictTargetAsync(IServiceProvider services, string targetId, CancellationToken ct)
    {
        if (!Guid.TryParse(targetId, out var userId))
        {
            return false;
        }

        await services.GetRequiredService<HybridCache>().RemoveByTagAsync(UserSessionService.UserSessionsTag(userId), ct);
        return true;
    }
}
