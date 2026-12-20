using EnterpriseAdmin.Api.Common.Caching;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.CacheManagement.Dtos;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System;

namespace EnterpriseAdmin.Api.Modules.CacheManagement.Services;

public sealed class CacheManagementService(
    IAuthorizationScopeService authScope,
    IAuditWriter auditWriter,
    ICacheRegionRegistry registry,
    ICacheBackendDiagnostics diagnostics,
    ICacheTelemetryTracker telemetry,
    IAppCache appCache,
    IServiceProvider serviceProvider,
    TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<CacheOverviewDto> GetOverviewAsync(Guid userId, CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, SystemModule.CacheRead), ct);

        var stats = diagnostics.GetStats();
        var backendDto = new CacheBackendStatsDto(
            Provider: stats.Provider,
            IsDistributed: stats.IsDistributed,
            MemorySizeLimitMb: stats.MemorySizeLimitMb,
            DefaultExpirationMinutes: stats.DefaultExpirationMinutes,
            CurrentEntryCount: stats.CurrentEntryCount,
            CurrentEstimatedSizeBytes: stats.CurrentEstimatedSizeBytes,
            TotalHits: stats.TotalHits,
            TotalMisses: stats.TotalMisses,
            HitRatioPercent: ComputeHitRatio(stats.TotalHits, stats.TotalMisses),
            AuthGeneration: stats.AuthGeneration,
            AuthTrackedTagCount: stats.AuthTrackedTagCount);

        var regions = registry.All.Select(reg =>
        {
            var desc = reg.Descriptor;
            var snap = telemetry.GetSnapshot(desc.Key);
            var expirationMinutes = (int)Math.Max(1, Math.Round(appCache.ResolveExpiration(desc.Key).TotalMinutes));

            return new CacheRegionDto(
                Key: desc.Key,
                DisplayName: desc.DisplayName,
                ModuleKey: desc.ModuleKey,
                Tag: desc.Tag,
                Description: desc.Description,
                AutoInvalidationNote: desc.AutoInvalidationNote,
                ExpirationMinutes: expirationMinutes,
                SupportsTargetEviction: desc.SupportsTargetEviction,
                TargetKind: desc.TargetKind,
                TargetHint: desc.TargetHint,
                SupportsWarmup: desc.SupportsWarmup,
                SupportsPreview: desc.SupportsPreview,
                EvictionWarning: desc.EvictionWarning,
                Hits: snap.Hits,
                Misses: snap.Misses,
                HitRatioPercent: ComputeHitRatio(snap.Hits, snap.Misses),
                AutoEvictions: snap.AutoEvictions,
                ManualEvictions: snap.ManualEvictions,
                Warmups: snap.Warmups,
                LastManualEvictedAtUtc: snap.LastManualEvictedAtUtc,
                LastManualEvictedBy: snap.LastManualEvictedBy);
        }).ToList();

        return new CacheOverviewDto(_timeProvider.GetUtcNow().UtcDateTime, backendDto, regions);
    }

    public async Task<CacheRegionPreviewDto> PreviewRegionAsync(CacheRegionCommand command, CancellationToken ct)
    {
        var userId = command.UserId;
        var regionKey = command.RegionKey;
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, SystemModule.CacheRead), ct);

        var region = ResolveRegionOrThrow(regionKey);
        if (!region.Descriptor.SupportsPreview)
        {
            throw ApiException.BadRequest(
                "CACHE_PREVIEW_NOT_SUPPORTED",
                $"缓存域「{region.Descriptor.DisplayName}」包含安全敏感数据，不支持诊断预览");
        }

        var preview = await region.PreviewAsync(serviceProvider, ct)
            ?? throw ApiException.BadRequest("CACHE_PREVIEW_NOT_SUPPORTED", "该缓存域不支持诊断预览");

        return new CacheRegionPreviewDto(
            preview.RegionKey,
            preview.GeneratedAtUtc,
            preview.ItemCount,
            preview.Summary,
            preview.Items.Select(i => new CachePreviewItemDto(i.Key, i.Label, i.Detail, i.Status)).ToList());
    }

    public async Task<CacheOperationResultDto> EvictRegionAsync(
        CacheRegionCommand command,
        CancellationToken ct)
    {
        var userId = command.UserId;
        var regionKey = command.RegionKey;
        var traceId = command.TraceId!;
        var (actor, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, SystemModule.CacheManage), ct);
        var region = ResolveRegionOrThrow(regionKey);
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;

        await region.EvictAllAsync(serviceProvider, ct);
        telemetry.RecordManualEviction(region.Descriptor.Key, nowUtc, actor.UserName);

        await auditWriter.WriteImmediateAsync(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                actor.UserId,
                actor.UserName,
                "cache.evict_region",
                "CacheRegion",
                region.Descriptor.Key,
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["cacheRegion"] = region.Descriptor.Key,
                    ["cacheEvictScope"] = "region"
                }
            ),

            ct
        );

        return new CacheOperationResultDto(
            Operation: "evict_region",
            AffectedRegions: [region.Descriptor.Key],
            TargetId: null,
            ExecutedAtUtc: nowUtc,
            Message: $"已清理缓存域「{region.Descriptor.DisplayName}」");
    }

    public async Task<CacheOperationResultDto> EvictTargetAsync(
        EvictCacheTargetCommand command,
        CancellationToken ct)
    {
        var userId = command.UserId;
        var regionKey = command.RegionKey;
        var request = command.Request;
        var traceId = command.TraceId;
        var (actor, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, SystemModule.CacheManage), ct);
        var region = ResolveRegionOrThrow(regionKey);
        if (!region.Descriptor.SupportsTargetEviction)
        {
            throw ApiException.BadRequest(
                "CACHE_TARGET_EVICTION_NOT_SUPPORTED",
                $"缓存域「{region.Descriptor.DisplayName}」不支持按目标精准失效");
        }

        var targetId = request.TargetId.Trim();
        if (string.IsNullOrWhiteSpace(targetId))
        {
            throw ApiException.BadRequest("CACHE_TARGET_INVALID", "清理目标标识不能为空");
        }

        var accepted = await region.EvictTargetAsync(serviceProvider, targetId, ct);
        if (!accepted)
        {
            throw ApiException.BadRequest(
                "CACHE_TARGET_INVALID",
                region.Descriptor.TargetKind is "user" or "role"
                    ? "清理目标标识必须为有效的 GUID"
                    : "清理目标标识格式无效");
        }

        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        telemetry.RecordManualEviction(region.Descriptor.Key, nowUtc, actor.UserName);

        await auditWriter.WriteImmediateAsync(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                actor.UserId,
                actor.UserName,
                "cache.evict_target",
                "CacheRegion",
                region.Descriptor.Key,
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["cacheRegion"] = region.Descriptor.Key,
                    ["cacheTargetId"] = targetId,
                    ["cacheEvictScope"] = "target"
                }
            ),

            ct
        );

        return new CacheOperationResultDto(
            Operation: "evict_target",
            AffectedRegions: [region.Descriptor.Key],
            TargetId: targetId,
            ExecutedAtUtc: nowUtc,
            Message: $"已精准失效缓存域「{region.Descriptor.DisplayName}」目标 {targetId}");
    }

    public async Task<CacheOperationResultDto> WarmupRegionAsync(
        CacheRegionCommand command,
        CancellationToken ct)
    {
        var userId = command.UserId;
        var regionKey = command.RegionKey;
        var traceId = command.TraceId!;
        var (actor, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, SystemModule.CacheManage), ct);
        var region = ResolveRegionOrThrow(regionKey);
        if (!region.Descriptor.SupportsWarmup)
        {
            throw ApiException.BadRequest(
                "CACHE_WARMUP_NOT_SUPPORTED",
                $"缓存域「{region.Descriptor.DisplayName}」为按需加载域，不支持主动预热");
        }

        await region.WarmupAsync(serviceProvider, ct);
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        telemetry.RecordWarmup(region.Descriptor.Key);

        await auditWriter.WriteImmediateAsync(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                actor.UserId,
                actor.UserName,
                "cache.warmup_region",
                "CacheRegion",
                region.Descriptor.Key,
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["cacheRegion"] = region.Descriptor.Key,
                    ["cacheEvictScope"] = "warmup"
                }
            ),

            ct
        );

        return new CacheOperationResultDto(
            Operation: "warmup_region",
            AffectedRegions: [region.Descriptor.Key],
            TargetId: null,
            ExecutedAtUtc: nowUtc,
            Message: $"已完成缓存域「{region.Descriptor.DisplayName}」预热");
    }

    public async Task<CacheOperationResultDto> EvictAllAsync(CacheOperationCommand command, CancellationToken ct)
    {
        var userId = command.UserId;
        var traceId = command.TraceId;
        var (actor, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, SystemModule.CacheManage), ct);
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var affected = new List<string>(registry.All.Count);

        foreach (var region in registry.All)
        {
            await region.EvictAllAsync(serviceProvider, ct);
            telemetry.RecordManualEviction(region.Descriptor.Key, nowUtc, actor.UserName);
            affected.Add(region.Descriptor.Key);
        }

        await diagnostics.CompactAsync(ct);

        await auditWriter.WriteImmediateAsync(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                actor.UserId,
                actor.UserName,
                "cache.evict_all",
                "CacheRegion",
                "*",
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["cacheEvictScope"] = "all",
                    ["cacheAffectedRegions"] = string.Join(',', affected)
                }
            ),

            ct
        );

        return new CacheOperationResultDto(
            Operation: "evict_all",
            AffectedRegions: affected,
            TargetId: null,
            ExecutedAtUtc: nowUtc,
            Message: $"已清空全部 {affected.Count} 个受管缓存域");
    }

    public async Task<CacheOperationResultDto> WarmupAllAsync(CacheOperationCommand command, CancellationToken ct)
    {
        var userId = command.UserId;
        var traceId = command.TraceId;
        var (actor, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, SystemModule.CacheManage), ct);
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var warmed = new List<string>();

        foreach (var region in registry.All)
        {
            if (!region.Descriptor.SupportsWarmup)
            {
                continue;
            }

            await region.WarmupAsync(serviceProvider, ct);
            telemetry.RecordWarmup(region.Descriptor.Key);
            warmed.Add(region.Descriptor.Key);
        }

        await auditWriter.WriteImmediateAsync(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                actor.UserId,
                actor.UserName,
                "cache.warmup_all",
                "CacheRegion",
                "*",
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["cacheEvictScope"] = "warmup_all",
                    ["cacheAffectedRegions"] = string.Join(',', warmed)
                }
            ),

            ct
        );

        return new CacheOperationResultDto(
            Operation: "warmup_all",
            AffectedRegions: warmed,
            TargetId: null,
            ExecutedAtUtc: nowUtc,
            Message: $"已完成全部 {warmed.Count} 个公共缓存域预热");
    }

    private ICacheRegionRegistration ResolveRegionOrThrow(string regionKey) =>
        registry.Find(regionKey)
        ?? throw ApiException.NotFound("CACHE_REGION_NOT_FOUND", $"缓存域 '{regionKey}' 不存在");

    private static double? ComputeHitRatio(long? hits, long? misses)
    {
        if (!hits.HasValue || !misses.HasValue)
        {
            return null;
        }

        var total = hits.Value + misses.Value;
        if (total <= 0)
        {
            return null;
        }

        return Math.Round((double)hits.Value / total * 100d, 2);
    }
}
