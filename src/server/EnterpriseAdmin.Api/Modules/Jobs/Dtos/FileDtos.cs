using EnterpriseAdmin.Api.Common.Files;

namespace EnterpriseAdmin.Api.Modules.Jobs.Dtos;

public sealed record StoredFileDto(
    Guid Id,
    string OriginalFileName,
    string ContentType,
    long SizeBytes,
    DateTime CreatedAtUtc,
    string Purpose = "general") : IFileMetadataSnapshot;

public sealed record FilePurposeSpecDto(
    string Purpose,
    string Label,
    long MaxSizeBytes,
    IReadOnlyList<string> AllowedExtensions,
    int RetentionHours);

public sealed record FilePurposesResponseDto(
    bool FileStorageEnabled,
    IReadOnlyList<FilePurposeSpecDto> Purposes);

public sealed record FileLinkSummaryDto(
    Guid Id,
    string ResourceType,
    string ResourceId,
    string Purpose,
    DateTime CreatedAtUtc);

public sealed record FileListItemDto(
    Guid Id,
    string OriginalFileName,
    string ContentType,
    long SizeBytes,
    string Purpose,
    string Status,
    bool CanPreview,
    bool CanDownload,
    int LinkCount,
    IReadOnlyList<FileLinkSummaryDto> Links,
    DateTime CreatedAtUtc,
    DateTime? ExpiresAtUtc,
    DateTime? DeletedAtUtc);

public sealed record FileStorageStatsDto(
    bool FileStorageEnabled,
    long ActiveBytes,
    int ActiveCount,
    int LinkedCount,
    int DeletedCount,
    int ExpiredCount,
    int MissingCount,
    int PendingCleanupCount);

public sealed record FileListFilters(
    int? Page = null,
    int? PageSize = null,
    string? Keyword = null,
    string? Purpose = null,
    string? ContentType = null,
    string? Status = null,
    long? MinSizeBytes = null,
    long? MaxSizeBytes = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null);
