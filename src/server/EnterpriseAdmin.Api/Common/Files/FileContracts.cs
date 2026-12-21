namespace EnterpriseAdmin.Api.Common.Files;

public sealed record FilePurpose(
    string Code,
    string Label,
    string[]? Extensions,
    int RetentionHours,
    bool AllowOwnerDownload,
    string? ExtensionError = null,
    string? ExtensionMessage = null)
{
    public const string General = "general";
    public const string Avatar = "avatar";
    public const long MaxAvatarBytes = 2 * 1024 * 1024;
}

public sealed record FileResource(string Purpose, string Type, Guid Id);

public sealed record ReferencedFile(Guid Id, string OriginalFileName, string ContentType);

public sealed record FileUploadCommand(
    Guid UserId,
    string FileName,
    long SizeBytes,
    string? Purpose,
    string TraceId);

public sealed record FileAccessQuery(Guid UserId, Guid FileId);

public sealed record AvatarSourceFile(Guid Id, string ContentType);

public sealed record AvatarLinkChange(bool SourceValid, int RemovedLinks);

/// <summary>Avatar-specific file lifecycle operations enlisted in the caller's DbContext transaction.</summary>
public interface IAvatarFileManager
{
    Task<AvatarSourceFile?> FindActiveSourceAsync(Guid ownerId, Guid fileId, DateTime utcNow, CancellationToken ct);
    Task<AvatarLinkChange> ReplaceAsync(Guid ownerId, Guid resourceId, Guid? fileId, DateTime utcNow, TimeSpan retention, CancellationToken ct);
}

public sealed record OpenedFileContent(Stream Stream, string ContentType, string? FileName = null);

public sealed record FileStorageAggregateStats(
    long ActiveBytes,
    int ActiveCount,
    int LinkedCount,
    int DeletedCount,
    int ExpiredCount,
    int MissingCount,
    int PendingCleanupCount);

public interface IFileStorageStatisticsReader
{
    Task<FileStorageAggregateStats> GetAggregateStatsAsync(DateTime utcNow, CancellationToken ct);
}

public sealed record OpenFileSourceQuery(Guid Owner, Guid FileId, string Purpose, FileResource? ConfirmedResource);

public sealed record ClaimFileSourceCommand(Guid Owner, Guid FileId, FileResource Resource);

public sealed record ReleaseFileSourceCommand(Guid FileId, FileResource Resource);

public sealed record ReplaceFileAttachmentsCommand(Guid Owner, FileResource Resource, Guid[] FileIds);

public sealed record OpenFileAttachmentQuery(
    FileResource Resource,
    Guid FileId,
    IQueryable<Guid> VisibleResourceIds);

/// <summary>
/// File references enlist in the caller's scoped database transaction; the owning module decides resource visibility.
/// </summary>
public interface IFileReferences
{
    bool Enabled { get; }

    Task<(Stream Stream, ReferencedFile File)> OpenSourceAsync(OpenFileSourceQuery query, CancellationToken ct);

    Task ClaimSourceAsync(ClaimFileSourceCommand command, CancellationToken ct);

    Task ReleaseSourceAsync(ReleaseFileSourceCommand command, CancellationToken ct);

    Task ReplaceAttachmentsAsync(ReplaceFileAttachmentsCommand command, CancellationToken ct);

    Task<List<ReferencedFile>> ListAsync(FileResource resource, CancellationToken ct);

    Task<(Stream Stream, ReferencedFile File)> OpenAttachmentAsync(OpenFileAttachmentQuery query, CancellationToken ct);
}

public interface IFileStorage
{
    long MaxUploadSizeBytes { get; }

    string CreateKey(string extension);

    Task WriteAsync(string storageKey, Stream content, CancellationToken ct);

    Task<Stream?> OpenReadAsync(string storageKey, CancellationToken ct);

    Task DeleteAsync(string storageKey, CancellationToken ct);
}

public static class FileStorageRetention
{
    public const int StagingHours = 24;
}

/// <summary>
/// Cross-module contract implemented by stored file entities and upload DTOs
/// so automatic logging filters and EF interceptors can inspect file metadata without coupling to module internals.
/// </summary>
public interface IFileMetadataSnapshot
{
    Guid Id { get; }
    string OriginalFileName { get; }
    string ContentType { get; }
    long SizeBytes { get; }
    string Purpose { get; }
}

public interface IStoredFileLifecycleSnapshot : IFileMetadataSnapshot
{
    string StorageKey { get; }
    string Status { get; }
}
