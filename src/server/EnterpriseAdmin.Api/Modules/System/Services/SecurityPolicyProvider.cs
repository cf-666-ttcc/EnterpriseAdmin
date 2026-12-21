using System.Globalization;
using EnterpriseAdmin.Api.Common.Caching;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.System.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;

namespace EnterpriseAdmin.Api.Modules.System.Services;

public sealed record SecurityPolicySnapshot(
    int PasswordMinLength,
    bool PasswordRequireDigit,
    bool PasswordRequireLowercase,
    bool PasswordRequireUppercase,
    bool PasswordRequireNonAlphanumeric,
    int LockoutMaxFailedAttempts,
    int LockoutMinutes,
    int SessionIdleTimeoutMinutes,
    int SessionAbsoluteTimeoutHours,
    string AdminIpAllowlist,
    bool MaintenanceModeEnabled,
    string MaintenanceMessage,
    string MaintenanceAllowIps,
    bool SiteBannerEnabled,
    string SiteBannerMessage,
    string SiteBannerLevel,
    bool RetentionCleanupEnabled,
    int AuditRetentionDays,
    int LoginLogRetentionDays,
    int RevokedSessionRetentionDays,
    int ReadNotificationRetentionDays,
    int JobExecutionRetentionDays,
    int MonitoringSampleRetentionDays,
    string RequestLogMode = SystemSettingValidator.DefaultRequestLogMode,
    int SlowRequestThresholdMs = 1000,
    bool DiffLogEnabled = true,
    bool ExceptionLogRecord4xx = false,
    int ExceptionLogRetentionDays = 90,
    int DiffLogRetentionDays = 90,
    int RequestLogRetentionDays = 30,
    int MessageLogRetentionDays = 90,
    int EventLogRetentionDays = 90,
    int FileLogRetentionDays = 90)
{
    public static SecurityPolicySnapshot Default { get; } = new(
        PasswordMinLength: 8,
        PasswordRequireDigit: true,
        PasswordRequireLowercase: true,
        PasswordRequireUppercase: true,
        PasswordRequireNonAlphanumeric: false,
        LockoutMaxFailedAttempts: 5,
        LockoutMinutes: 15,
        SessionIdleTimeoutMinutes: 30,
        SessionAbsoluteTimeoutHours: 12,
        AdminIpAllowlist: string.Empty,
        MaintenanceModeEnabled: false,
        MaintenanceMessage: SystemSettingValidator.DefaultMaintenanceMessage,
        MaintenanceAllowIps: string.Empty,
        SiteBannerEnabled: false,
        SiteBannerMessage: string.Empty,
        SiteBannerLevel: SystemSettingValidator.DefaultSiteBannerLevel,
        RetentionCleanupEnabled: false,
        AuditRetentionDays: 180,
        LoginLogRetentionDays: 180,
        RevokedSessionRetentionDays: 30,
        ReadNotificationRetentionDays: 90,
        JobExecutionRetentionDays: 90,
        MonitoringSampleRetentionDays: 30,
        RequestLogMode: SystemSettingValidator.DefaultRequestLogMode,
        SlowRequestThresholdMs: 1000,
        DiffLogEnabled: true,
        ExceptionLogRecord4xx: false,
        ExceptionLogRetentionDays: 90,
        DiffLogRetentionDays: 90,
        RequestLogRetentionDays: 30,
        MessageLogRetentionDays: 90,
        EventLogRetentionDays: 90,
        FileLogRetentionDays: 90);
}

public interface ISecurityPolicyProvider
{
    Task<SecurityPolicySnapshot> GetSnapshotAsync(CancellationToken ct = default);
    ValueTask InvalidateAsync(CancellationToken ct = default);
}

public sealed class SecurityPolicyProvider : ISecurityPolicyProvider
{
    public const string CacheRegionKey = "system.security-policy";
    public const string CacheTag = "system:security-policy";
    private const string CacheEntryKey = "system:security-policy:snapshot";

    private static readonly string[] TrackedKeys =
    [
        SystemSettingValidator.PasswordMinLength,
        SystemSettingValidator.PasswordRequireDigit,
        SystemSettingValidator.PasswordRequireLowercase,
        SystemSettingValidator.PasswordRequireUppercase,
        SystemSettingValidator.PasswordRequireNonAlphanumeric,
        SystemSettingValidator.LockoutMaxFailedAttempts,
        SystemSettingValidator.LockoutMinutes,
        SystemSettingValidator.SessionIdleTimeoutMinutes,
        SystemSettingValidator.SessionAbsoluteTimeoutHours,
        SystemSettingValidator.AdminIpAllowlist,
        SystemSettingValidator.MaintenanceModeEnabled,
        SystemSettingValidator.MaintenanceMessage,
        SystemSettingValidator.MaintenanceAllowIps,
        SystemSettingValidator.SiteBannerEnabled,
        SystemSettingValidator.SiteBannerMessage,
        SystemSettingValidator.SiteBannerLevel,
        SystemSettingValidator.RetentionCleanupEnabled,
        SystemSettingValidator.AuditRetentionDays,
        SystemSettingValidator.LoginLogRetentionDays,
        SystemSettingValidator.ExceptionLogRetentionDays,
        SystemSettingValidator.DiffLogRetentionDays,
        SystemSettingValidator.RequestLogRetentionDays,
        SystemSettingValidator.MessageLogRetentionDays,
        SystemSettingValidator.EventLogRetentionDays,
        SystemSettingValidator.FileLogRetentionDays,
        SystemSettingValidator.RevokedSessionRetentionDays,
        SystemSettingValidator.ReadNotificationRetentionDays,
        SystemSettingValidator.JobExecutionRetentionDays,
        SystemSettingValidator.MonitoringSampleRetentionDays,
        SystemSettingValidator.RequestLogMode,
        SystemSettingValidator.SlowRequestThresholdMs,
        SystemSettingValidator.DiffLogEnabled,
        SystemSettingValidator.ExceptionLogRecord4xx
    ];

    private readonly AppDbContext _dbContext;
    private readonly SystemSettingValidator _validator;
    private readonly IAppCache? _appCache;
    private readonly HybridCache? _hybridCache;

    public SecurityPolicyProvider(
        AppDbContext dbContext,
        SystemSettingValidator validator,
        IAppCache? appCache = null,
        HybridCache? hybridCache = null)
    {
        _dbContext = dbContext;
        _validator = validator;
        _appCache = appCache;
        _hybridCache = hybridCache;
    }

    public async Task<SecurityPolicySnapshot> GetSnapshotAsync(CancellationToken ct = default)
    {
        if (_appCache is not null)
        {
            return await _appCache.GetOrCreateAsync(
                CacheRegionKey,
                CacheEntryKey,
                async token => await LoadSnapshotAsync(token),
                [CacheTag],
                ct: ct);
        }

        if (_hybridCache is not null)
        {
            return await _hybridCache.GetOrCreateAsync(
                CacheEntryKey,
                async token => await LoadSnapshotAsync(token),
                new HybridCacheEntryOptions
                {
                    LocalCacheExpiration = TimeSpan.FromMinutes(2),
                    Flags = HybridCacheEntryFlags.DisableDistributedCache
                },
                [CacheTag],
                ct);
        }

        return await LoadSnapshotAsync(ct);
    }

    public ValueTask InvalidateAsync(CancellationToken ct = default) =>
        _appCache is not null
            ? _appCache.RemoveByTagAsync(CacheRegionKey, CacheTag, ct)
            : _hybridCache?.RemoveByTagAsync(CacheTag, ct) ?? ValueTask.CompletedTask;

    private async Task<SecurityPolicySnapshot> LoadSnapshotAsync(CancellationToken ct)
    {
        var saved = await _dbContext.SystemSettings
            .AsNoTracking()
            .Where(s => TrackedKeys.Contains(s.Key))
            .ToDictionaryAsync(s => s.Key, s => s.Value, StringComparer.Ordinal, ct);

        string ResolveStr(string key, string fallback) =>
            _validator.Definitions.TryGetValue(key, out var def)
                ? def.Resolve(saved.GetValueOrDefault(key))
                : fallback;

        bool ResolveBool(string key, bool fallback) =>
            bool.TryParse(ResolveStr(key, fallback ? "true" : "false"), out var b) ? b : fallback;

        int ResolveInt(string key, int fallback, int min, int max) =>
            int.TryParse(ResolveStr(key, fallback.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture, out var val)
                ? Math.Clamp(val, min, max)
                : fallback;

        var d = SecurityPolicySnapshot.Default;
        return new SecurityPolicySnapshot(
            PasswordMinLength: ResolveInt(SystemSettingValidator.PasswordMinLength, d.PasswordMinLength, 8, 64),
            PasswordRequireDigit: ResolveBool(SystemSettingValidator.PasswordRequireDigit, d.PasswordRequireDigit),
            PasswordRequireLowercase: ResolveBool(SystemSettingValidator.PasswordRequireLowercase, d.PasswordRequireLowercase),
            PasswordRequireUppercase: ResolveBool(SystemSettingValidator.PasswordRequireUppercase, d.PasswordRequireUppercase),
            PasswordRequireNonAlphanumeric: ResolveBool(SystemSettingValidator.PasswordRequireNonAlphanumeric, d.PasswordRequireNonAlphanumeric),
            LockoutMaxFailedAttempts: ResolveInt(SystemSettingValidator.LockoutMaxFailedAttempts, d.LockoutMaxFailedAttempts, 3, 20),
            LockoutMinutes: ResolveInt(SystemSettingValidator.LockoutMinutes, d.LockoutMinutes, 1, 1440),
            SessionIdleTimeoutMinutes: ResolveInt(SystemSettingValidator.SessionIdleTimeoutMinutes, d.SessionIdleTimeoutMinutes, 5, 1440),
            SessionAbsoluteTimeoutHours: ResolveInt(SystemSettingValidator.SessionAbsoluteTimeoutHours, d.SessionAbsoluteTimeoutHours, 1, 168),
            AdminIpAllowlist: ResolveStr(SystemSettingValidator.AdminIpAllowlist, d.AdminIpAllowlist),
            MaintenanceModeEnabled: ResolveBool(SystemSettingValidator.MaintenanceModeEnabled, d.MaintenanceModeEnabled),
            MaintenanceMessage: ResolveStr(SystemSettingValidator.MaintenanceMessage, d.MaintenanceMessage),
            MaintenanceAllowIps: ResolveStr(SystemSettingValidator.MaintenanceAllowIps, d.MaintenanceAllowIps),
            SiteBannerEnabled: ResolveBool(SystemSettingValidator.SiteBannerEnabled, d.SiteBannerEnabled),
            SiteBannerMessage: ResolveStr(SystemSettingValidator.SiteBannerMessage, d.SiteBannerMessage),
            SiteBannerLevel: ResolveStr(SystemSettingValidator.SiteBannerLevel, d.SiteBannerLevel),
            RetentionCleanupEnabled: ResolveBool(SystemSettingValidator.RetentionCleanupEnabled, d.RetentionCleanupEnabled),
            AuditRetentionDays: ResolveInt(SystemSettingValidator.AuditRetentionDays, d.AuditRetentionDays, 30, 3650),
            LoginLogRetentionDays: ResolveInt(SystemSettingValidator.LoginLogRetentionDays, d.LoginLogRetentionDays, 30, 3650),
            RevokedSessionRetentionDays: ResolveInt(SystemSettingValidator.RevokedSessionRetentionDays, d.RevokedSessionRetentionDays, 7, 365),
            ReadNotificationRetentionDays: ResolveInt(SystemSettingValidator.ReadNotificationRetentionDays, d.ReadNotificationRetentionDays, 7, 365),
            JobExecutionRetentionDays: ResolveInt(SystemSettingValidator.JobExecutionRetentionDays, d.JobExecutionRetentionDays, 7, 365),
            MonitoringSampleRetentionDays: ResolveInt(SystemSettingValidator.MonitoringSampleRetentionDays, d.MonitoringSampleRetentionDays, 7, 365),
            RequestLogMode: ResolveStr(SystemSettingValidator.RequestLogMode, d.RequestLogMode),
            SlowRequestThresholdMs: ResolveInt(SystemSettingValidator.SlowRequestThresholdMs, d.SlowRequestThresholdMs, 100, 30000),
            DiffLogEnabled: ResolveBool(SystemSettingValidator.DiffLogEnabled, d.DiffLogEnabled),
            ExceptionLogRecord4xx: ResolveBool(SystemSettingValidator.ExceptionLogRecord4xx, d.ExceptionLogRecord4xx),
            ExceptionLogRetentionDays: ResolveInt(SystemSettingValidator.ExceptionLogRetentionDays, d.ExceptionLogRetentionDays, 7, 3650),
            DiffLogRetentionDays: ResolveInt(SystemSettingValidator.DiffLogRetentionDays, d.DiffLogRetentionDays, 7, 3650),
            RequestLogRetentionDays: ResolveInt(SystemSettingValidator.RequestLogRetentionDays, d.RequestLogRetentionDays, 3, 365),
            MessageLogRetentionDays: ResolveInt(SystemSettingValidator.MessageLogRetentionDays, d.MessageLogRetentionDays, 7, 3650),
            EventLogRetentionDays: ResolveInt(SystemSettingValidator.EventLogRetentionDays, d.EventLogRetentionDays, 7, 3650),
            FileLogRetentionDays: ResolveInt(SystemSettingValidator.FileLogRetentionDays, d.FileLogRetentionDays, 7, 3650));
    }
}

internal sealed class SecurityPolicyCacheRegion : ICacheRegionRegistration
{
    public CacheRegionDescriptor Descriptor { get; } = new(
        Key: SecurityPolicyProvider.CacheRegionKey,
        DisplayName: "安全策略与运维配置",
        ModuleKey: "system",
        Tag: SecurityPolicyProvider.CacheTag,
        Description: "缓存动态密码复杂度、登录锁定阈值、会话超时、维护模式开关及数据保留天数快照。",
        AutoInvalidationNote: "保存或回滚系统参数分组后自动按 Tag 精准失效。",
        SupportsTargetEviction: false,
        SupportsWarmup: true,
        SupportsPreview: true);

    public ValueTask EvictAllAsync(IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<HybridCache>().RemoveByTagAsync(SecurityPolicyProvider.CacheTag, ct);

    public async ValueTask WarmupAsync(IServiceProvider services, CancellationToken ct)
    {
        var provider = services.GetRequiredService<ISecurityPolicyProvider>();
        await provider.GetSnapshotAsync(ct);
    }

    public async Task<CacheRegionPreview?> PreviewAsync(IServiceProvider services, CancellationToken ct)
    {
        var provider = services.GetRequiredService<ISecurityPolicyProvider>();
        var clock = services.GetService<TimeProvider>() ?? TimeProvider.System;
        var s = await provider.GetSnapshotAsync(ct);

        var items = new List<CachePreviewItem>
        {
            new("maintenance", "维护模式", s.MaintenanceModeEnabled ? "已开启" : "正常服务"),
            new("banner", "全站横幅", s.SiteBannerEnabled ? $"已开启 ({s.SiteBannerLevel})" : "未开启"),
            new("credentialPolicy", "密码策略", $"最小 {s.PasswordMinLength} 位" +
                $"（数字:{(s.PasswordRequireDigit ? "是" : "否")} / 小写:{(s.PasswordRequireLowercase ? "是" : "否")} / 大写:{(s.PasswordRequireUppercase ? "是" : "否")} / 特殊:{(s.PasswordRequireNonAlphanumeric ? "是" : "否")}）"),
            new("lockout", "登录锁定", $"连续失败 {s.LockoutMaxFailedAttempts} 次锁定 {s.LockoutMinutes} 分钟"),
            new("session", "会话超时", $"空闲 {s.SessionIdleTimeoutMinutes} 分钟 / 绝对 {s.SessionAbsoluteTimeoutHours} 小时"),
            new("ipAllowlist", "IP 白名单", string.IsNullOrWhiteSpace(s.AdminIpAllowlist) ? "未启用（不限制）" : $"已配置 {s.AdminIpAllowlist.Split(',', StringSplitOptions.RemoveEmptyEntries).Length} 条规则"),
            new("retention", "数据保留清理", s.RetentionCleanupEnabled ? $"已启用（审计 {s.AuditRetentionDays} 天 / 登录 {s.LoginLogRetentionDays} 天）" : "未启用")
        };

        return new CacheRegionPreview(
            Descriptor.Key,
            clock.GetUtcNow().UtcDateTime,
            items.Count,
            $"维护模式：{(s.MaintenanceModeEnabled ? "开启" : "关闭")}；密码最小长度 {s.PasswordMinLength} 位；空闲超时 {s.SessionIdleTimeoutMinutes} 分钟。",
            items);
    }
}
