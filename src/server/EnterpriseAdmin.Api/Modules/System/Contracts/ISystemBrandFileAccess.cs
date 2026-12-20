using EnterpriseAdmin.Api.Common.Files;

namespace EnterpriseAdmin.Api.Modules.System.Contracts;

public sealed record BrandFileCandidate(
    Guid Id,
    Guid OwnerId,
    string Purpose,
    string Status,
    long SizeBytes,
    string ContentType,
    DateTime? ExpiresAtUtc);

/// <summary>
/// File adapter contract used by System for its fixed brand-logo resource.
/// The owning file module retains all database and storage access.
/// </summary>
public interface ISystemBrandFileAccess
{
    Task<bool> IsActiveAttachmentAsync(FileResource resource, Guid fileId, CancellationToken ct);

    Task<OpenedFileContent> OpenActiveAttachmentAsync(FileResource resource, Guid fileId, CancellationToken ct);

    Task<BrandFileCandidate?> GetCandidateAsync(Guid fileId, CancellationToken ct);

    Task<bool> IsLinkedToResourceAsync(Guid fileId, FileResource resource, CancellationToken ct);

    Task<bool> HasOtherLinksAsync(Guid fileId, FileResource resource, CancellationToken ct);
}
