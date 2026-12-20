using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Files;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Jobs.Persistence;

/// <summary>EF/storage adapter for System's site-brand file resource.</summary>
public sealed class EfSystemBrandFileAccess(AppDbContext db, IFileStorage? storage = null) : ISystemBrandFileAccess
{
    public Task<bool> IsActiveAttachmentAsync(FileResource resource, Guid fileId, CancellationToken ct) =>
        db.FileLinks.AsNoTracking().AnyAsync(link =>
            link.FileId == fileId
            && link.ResourceType == resource.Type
            && link.ResourceId == resource.Id.ToString()
            && link.Purpose == resource.Purpose
            && link.File != null
            && link.File.Status == "Active"
            && link.File.Purpose == resource.Purpose, ct);

    public async Task<OpenedFileContent> OpenActiveAttachmentAsync(
        FileResource resource,
        Guid fileId,
        CancellationToken ct)
    {
        if (storage is null)
        {
            throw ApiException.NotFound("BRAND_LOGO_NOT_FOUND", "当前未配置自定义品牌 Logo");
        }

        var file = await db.FileLinks.AsNoTracking()
            .Where(link => link.FileId == fileId
                && link.ResourceType == resource.Type
                && link.ResourceId == resource.Id.ToString()
                && link.Purpose == resource.Purpose
                && link.File != null
                && link.File.Status == "Active"
                && link.File.Purpose == resource.Purpose)
            .Select(link => new { link.File!.StorageKey, link.File.ContentType, link.File.OriginalFileName })
            .FirstOrDefaultAsync(ct)
            ?? throw ApiException.NotFound("BRAND_LOGO_NOT_FOUND", "品牌 Logo 文件不存在或已失效");

        var stream = await storage.OpenReadAsync(file.StorageKey, ct)
            ?? throw ApiException.NotFound("BRAND_LOGO_NOT_FOUND", "品牌 Logo 文件内容已清理");
        return new OpenedFileContent(stream, file.ContentType, file.OriginalFileName);
    }

    public Task<BrandFileCandidate?> GetCandidateAsync(Guid fileId, CancellationToken ct) =>
        db.Files.AsNoTracking()
            .Where(file => file.Id == fileId)
            .Select(file => new BrandFileCandidate(
                file.Id,
                file.OwnerId,
                file.Purpose,
                file.Status,
                file.SizeBytes,
                file.ContentType,
                file.ExpiresAtUtc))
            .FirstOrDefaultAsync(ct);

    public Task<bool> IsLinkedToResourceAsync(Guid fileId, FileResource resource, CancellationToken ct) =>
        db.FileLinks.AsNoTracking().AnyAsync(link =>
            link.FileId == fileId
            && link.ResourceType == resource.Type
            && link.ResourceId == resource.Id.ToString()
            && link.Purpose == resource.Purpose, ct);

    public Task<bool> HasOtherLinksAsync(Guid fileId, FileResource resource, CancellationToken ct) =>
        db.FileLinks.AsNoTracking().AnyAsync(link => link.FileId == fileId
            && !(link.ResourceType == resource.Type
                && link.ResourceId == resource.Id.ToString()
                && link.Purpose == resource.Purpose), ct);
}
