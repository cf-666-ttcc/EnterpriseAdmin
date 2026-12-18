using System.ComponentModel.DataAnnotations;

namespace EnterpriseAdmin.Api.Modules.CacheManagement.Dtos;

public sealed record CacheBackendStatsDto(
    string Provider,
    bool IsDistributed,
    int MemorySizeLimitMb,
    int DefaultExpirationMinutes,
    long? CurrentEntryCount,
    long? CurrentEstimatedSizeBytes,
    long? TotalHits,
    long? TotalMisses,
    double? HitRatioPercent,
    long? AuthGeneration,
    int? AuthTrackedTagCount);

public sealed record CacheRegionDto(
    string Key,
    string DisplayName,
    string ModuleKey,
    string Tag,
    string Description,
    string AutoInvalidationNote,
    int ExpirationMinutes,
    bool SupportsTargetEviction,
    string? TargetKind,
    string? TargetHint,
    bool SupportsWarmup,
    bool SupportsPreview,
    string? EvictionWarning,
    long Hits,
    long Misses,
    double? HitRatioPercent,
    long AutoEvictions,
    long ManualEvictions,
    long Warmups,
    DateTime? LastManualEvictedAtUtc,
    string? LastManualEvictedBy);

public sealed record CacheOverviewDto(
    DateTime GeneratedAtUtc,
    CacheBackendStatsDto Backend,
    IReadOnlyList<CacheRegionDto> Regions);

public sealed record CachePreviewItemDto(
    string Key,
    string Label,
    string? Detail,
    string? Status);

public sealed record CacheRegionPreviewDto(
    string RegionKey,
    DateTime GeneratedAtUtc,
    int ItemCount,
    string Summary,
    IReadOnlyList<CachePreviewItemDto> Items);

public sealed record EvictCacheTargetRequest(
    [Required(ErrorMessage = "请提供清理目标标识")]
    [StringLength(128, MinimumLength = 1, ErrorMessage = "清理目标标识长度须在 1 到 128 个字符之间")]
    string TargetId);

public sealed record CacheOperationResultDto(
    string Operation,
    IReadOnlyList<string> AffectedRegions,
    string? TargetId,
    DateTime ExecutedAtUtc,
    string Message);
