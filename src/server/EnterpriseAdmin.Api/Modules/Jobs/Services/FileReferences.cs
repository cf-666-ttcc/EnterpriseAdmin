using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Jobs.Services;

internal sealed class FileReferences(AppDbContext db, TimeProvider clock, IFileStorage? storage = null) : IFileReferences
{
    public bool Enabled => storage != null;
    private IFileStorage Storage => storage ?? throw ApiException.Conflict("FILE_STORAGE_DISABLED", "文件服务未启用");
    private IQueryable<FileLink> Links(FileResource resource) => db.FileLinks.Where(l =>
        l.ResourceType == resource.Type && l.ResourceId == resource.Id.ToString() && l.Purpose == resource.Purpose);

    private void StageLink(Guid owner, Guid fileId, FileResource resource, DateTime now) => db.FileLinks.Add(new FileLink
    {
        Id = Guid.CreateVersion7(), FileId = fileId, ResourceType = resource.Type, ResourceId = resource.Id.ToString(),
        Purpose = resource.Purpose, CreatedById = owner, CreatedAtUtc = now
    });

    public async Task<(Stream Stream, ReferencedFile File)> OpenSourceAsync(OpenFileSourceQuery source, CancellationToken ct)
    {
        var owner = source.Owner;
        var fileId = source.FileId;
        var purpose = source.Purpose;
        var confirmed = source.ConfirmedResource;
        var now = clock.GetUtcNow().UtcDateTime;
        var query = db.Files.AsNoTracking().Where(f => f.Id == fileId && f.OwnerId == owner &&
            f.Purpose == purpose && f.Status == "Active");
        if (confirmed == null) query = query.Where(f => f.ExpiresAtUtc > now);
        else
        {
            var linked = Links(confirmed).Select(l => l.FileId);
            query = query.Where(f => linked.Contains(f.Id));
        }
        var file = await query.SingleOrDefaultAsync(ct)
            ?? throw ApiException.Conflict("SOURCE_FILE_UNAVAILABLE", "文件不可用，请重新上传预览");
        var stream = await Storage.OpenReadAsync(file.StorageKey, ct)
            ?? throw ApiException.Conflict("SOURCE_FILE_MISSING", "文件已清理，请重新上传预览");
        return (stream, new(file.Id, file.OriginalFileName, file.ContentType));
    }

    public async Task ClaimSourceAsync(ClaimFileSourceCommand command, CancellationToken ct)
    {
        var owner = command.Owner;
        var fileId = command.FileId;
        var resource = command.Resource;
        var now = clock.GetUtcNow().UtcDateTime;
        var claimed = await db.Files.Where(f => f.Id == fileId && f.OwnerId == owner && f.Purpose == resource.Purpose &&
                f.Status == "Active" && f.ExpiresAtUtc > now)
            .ExecuteUpdateAsync(s => s.SetProperty(f => f.ExpiresAtUtc, now.AddHours(FileCenterService.StagingRetentionHours)), ct);
        if (claimed != 1) throw ApiException.Conflict("SOURCE_FILE_UNAVAILABLE", "文件已失效，请重新上传预览");
        // The UPDATE locks the file until the owning transaction commits. Recheck links after acquiring it.
        if (await db.FileLinks.AnyAsync(l => l.FileId == fileId, ct))
            throw ApiException.Conflict("SOURCE_FILE_IN_USE", "源文件已被其他批次占用，请重新上传");
        StageLink(owner, fileId, resource, now);
    }

    public async Task ReleaseSourceAsync(ReleaseFileSourceCommand command, CancellationToken ct) =>
        db.FileLinks.Remove(await Links(command.Resource).SingleAsync(l => l.FileId == command.FileId, ct));

    public async Task ReplaceAttachmentsAsync(ReplaceFileAttachmentsCommand command, CancellationToken ct)
    {
        var owner = command.Owner;
        var resource = command.Resource;
        var ids = command.FileIds;
        var now = clock.GetUtcNow().UtcDateTime;
        var links = await Links(resource).Include(l => l.File).ToListAsync(ct);
        foreach (var removed in links.Where(l => !ids.Contains(l.FileId)))
        {
            db.FileLinks.Remove(removed);
            removed.File!.ExpiresAtUtc = now.AddHours(FileCenterService.StagingRetentionHours);
        }
        if (ids.Length == 0) return;
        if (!Enabled) throw ApiException.Conflict("FILE_STORAGE_DISABLED", "文件服务未启用，可移除附件后发布");
        var files = await db.Files.Where(f => ids.Contains(f.Id) && f.OwnerId == owner && f.Purpose == resource.Purpose &&
            f.Status == "Active" && (f.ExpiresAtUtc == null || f.ExpiresAtUtc > now)).ToListAsync(ct);
        if (files.Count != ids.Length) throw ApiException.BadRequest("ATTACHMENT_INVALID", "附件无效或重复");
        var added = ids.Except(links.Select(l => l.FileId)).ToArray();
        if (await db.FileLinks.AnyAsync(l => added.Contains(l.FileId), ct))
            throw ApiException.Conflict("ATTACHMENT_IN_USE", "附件已被占用，请重新上传");
        foreach (var file in files.Where(f => added.Contains(f.Id)))
        {
            file.ExpiresAtUtc = null;
            StageLink(owner, file.Id, resource, now);
        }
    }

    private IQueryable<StoredFile> ActiveFiles(FileResource resource)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return Links(resource).Select(l => l.File!).Where(f => f.Purpose == resource.Purpose && f.Status == "Active" &&
            (f.ExpiresAtUtc == null || f.ExpiresAtUtc > now));
    }

    public Task<List<ReferencedFile>> ListAsync(FileResource resource, CancellationToken ct) =>
        ActiveFiles(resource).Select(f => new ReferencedFile(f.Id, f.OriginalFileName, f.ContentType)).ToListAsync(ct);

    public async Task<(Stream Stream, ReferencedFile File)> OpenAttachmentAsync(OpenFileAttachmentQuery query, CancellationToken ct)
    {
        var resource = query.Resource;
        var file = await ActiveFiles(resource).Where(f => f.Id == query.FileId && query.VisibleResourceIds.Contains(resource.Id))
            .SingleOrDefaultAsync(ct) ?? throw ApiException.NotFound("ATTACHMENT_UNAVAILABLE", "附件不可用");
        var stream = await Storage.OpenReadAsync(file.StorageKey, ct) ?? throw ApiException.NotFound();
        return (stream, new(file.Id, file.OriginalFileName, file.ContentType));
    }
}
