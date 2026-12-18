using EnterpriseAdmin.Api.Common.Caching;
using Microsoft.Extensions.Caching.Hybrid;

namespace EnterpriseAdmin.Api.Modules.System.Services;

internal sealed class DictionariesCacheRegion : ICacheRegionRegistration
{
    public CacheRegionDescriptor Descriptor { get; } = new(
        Key: DictionaryService.CacheRegionKey,
        DisplayName: "数据字典",
        ModuleKey: "system",
        Tag: DictionaryService.CacheTag,
        Description: "缓存全量数据字典列表及按编码查询的字典项明细，避免表单下拉与列表标签频繁查库。",
        AutoInvalidationNote: "字典类型或字典项新增、编辑、启停后按 Tag 自动失效。",
        SupportsTargetEviction: true,
        TargetKind: "dictionaryCode",
        TargetHint: "输入字典编码（例如 expense_category）精准清理该字典及其全量列表缓存",
        SupportsWarmup: true,
        SupportsPreview: true);

    public ValueTask EvictAllAsync(IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<HybridCache>().RemoveByTagAsync(DictionaryService.CacheTag, ct);

    public async ValueTask<bool> EvictTargetAsync(IServiceProvider services, string targetId, CancellationToken ct)
    {
        var code = targetId.Trim();
        if (string.IsNullOrWhiteSpace(code) || code.Length > 64)
        {
            return false;
        }

        var dictionaryService = services.GetRequiredService<DictionaryService>();
        await dictionaryService.EvictByCodeManuallyAsync(code, ct);
        return true;
    }

    public async ValueTask WarmupAsync(IServiceProvider services, CancellationToken ct)
    {
        var dictionaryService = services.GetRequiredService<DictionaryService>();
        await dictionaryService.ListAsync(ct);
    }

    public async Task<CacheRegionPreview?> PreviewAsync(IServiceProvider services, CancellationToken ct)
    {
        var dictionaryService = services.GetRequiredService<DictionaryService>();
        var clock = services.GetService<TimeProvider>() ?? TimeProvider.System;
        var list = await dictionaryService.ListAsync(ct);

        var activeCount = list.Count(d => d.IsActive);
        var totalItems = list.Sum(d => d.Items.Count);
        var items = list
            .Take(20)
            .Select(d => new CachePreviewItem(
                d.Code,
                d.Name,
                $"{d.Items.Count} 项",
                d.IsActive ? "Active" : "Inactive"))
            .ToList();

        return new CacheRegionPreview(
            Descriptor.Key,
            clock.GetUtcNow().UtcDateTime,
            list.Count,
            $"共 {list.Count} 组字典（启用 {activeCount} 组），合计 {totalItems} 个字典项。",
            items);
    }
}

internal sealed class PublicBrandCacheRegion : ICacheRegionRegistration
{
    public CacheRegionDescriptor Descriptor { get; } = new(
        Key: SystemSettingsService.PublicBrandRegionKey,
        DisplayName: "站点品牌与公共配置",
        ModuleKey: "system",
        Tag: SystemSettingsService.PublicBrandCacheTag,
        Description: "缓存登录页与工作台读取的站点名称、品牌主色、Logo 标记及默认区域设置。",
        AutoInvalidationNote: "品牌参数修改、恢复历史版本或上传/清除站点 Logo 后自动失效。",
        SupportsTargetEviction: false,
        SupportsWarmup: true,
        SupportsPreview: true);

    public ValueTask EvictAllAsync(IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<HybridCache>().RemoveByTagAsync(SystemSettingsService.PublicBrandCacheTag, ct);

    public async ValueTask WarmupAsync(IServiceProvider services, CancellationToken ct)
    {
        var settingsService = services.GetRequiredService<SystemSettingsService>();
        await settingsService.GetPublicBrandAsync(ct);
    }

    public async Task<CacheRegionPreview?> PreviewAsync(IServiceProvider services, CancellationToken ct)
    {
        var settingsService = services.GetRequiredService<SystemSettingsService>();
        var clock = services.GetService<TimeProvider>() ?? TimeProvider.System;
        var brand = await settingsService.GetPublicBrandAsync(ct);

        var items = new List<CachePreviewItem>
        {
            new("siteName", "站点名称", brand.SiteName),
            new("primaryColor", "品牌主色", brand.PrimaryColor),
            new("defaultLocale", "默认语言", brand.DefaultLocale),
            new("defaultTimezone", "默认时区", brand.DefaultTimezone),
            new("defaultDateFormat", "默认日期格式", brand.DefaultDateFormat),
            new("logo", "自定义 Logo", string.IsNullOrWhiteSpace(brand.LogoUrl) ? "未配置（使用默认图标）" : "已配置"),
        };

        return new CacheRegionPreview(
            Descriptor.Key,
            clock.GetUtcNow().UtcDateTime,
            items.Count,
            $"站点「{brand.SiteName}」，默认语言 {brand.DefaultLocale}，时区 {brand.DefaultTimezone}。",
            items);
    }
}
