namespace EnterpriseAdmin.Api.Modules.Jobs.Contracts;

public sealed record FilePurpose(string Code, string Label, string[]? Extensions, int RetentionHours,
    bool AllowOwnerDownload, string? ExtensionError = null, string? ExtensionMessage = null)
{
    public const string General = "general";
    public const string Avatar = "avatar";
    public const long MaxAvatarBytes = 2 * 1024 * 1024;
}

public sealed record FileResource(string Purpose, string Type, Guid Id);
public sealed record ReferencedFile(Guid Id, string OriginalFileName, string ContentType);

// All mutations enlist in the caller's scoped transaction. Only the owning module decides resource visibility.
public interface IFileReferences
{
    bool Enabled { get; }
    Task<(Stream Stream, ReferencedFile File)> OpenSourceAsync(Guid owner, Guid fileId, string purpose,
        FileResource? confirmed, CancellationToken ct);
    Task ClaimSourceAsync(Guid owner, Guid fileId, FileResource resource, CancellationToken ct);
    Task ReleaseSourceAsync(Guid fileId, FileResource resource, CancellationToken ct);
    Task ReplaceAttachmentsAsync(Guid owner, FileResource resource, Guid[] ids, CancellationToken ct);
    Task<List<ReferencedFile>> ListAsync(FileResource resource, CancellationToken ct);
    Task<(Stream Stream, ReferencedFile File)> OpenAttachmentAsync(FileResource resource, Guid fileId,
        IQueryable<Guid> visibleResourceIds, CancellationToken ct);
}

public sealed record FailedSourceRetention(string JobType, string ResourceType, string Purpose);
