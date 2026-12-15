using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Jobs.Controllers;

public sealed record StoredFileDto(
    Guid Id,
    string OriginalFileName,
    string ContentType,
    long SizeBytes,
    DateTime CreatedAtUtc);

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/files")]
[Authorize]
public sealed class FilesController : ControllerBase
{
    private readonly AppDbContext _dbContext;
    private readonly IFileStorage _fileStorage;
    private readonly IAuditWriter _auditWriter;
    private readonly TimeProvider _timeProvider;

    public FilesController(
        AppDbContext dbContext,
        IFileStorage fileStorage,
        IAuditWriter auditWriter,
        TimeProvider? timeProvider = null)
    {
        _dbContext = dbContext;
        _fileStorage = fileStorage;
        _auditWriter = auditWriter;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    [HttpPost]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("import")]
    [RequestSizeLimit(LocalFileStorage.MaxUploadBytes)]
    public async Task<ActionResult<StoredFileDto>> Upload(IFormFile file, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var safeContentType = LocalFileStorage.ValidateUpload(file.FileName, file.Length, _fileStorage.MaxUploadSizeBytes);

        var ext = Path.GetExtension(file.FileName);
        await using var stream = file.OpenReadStream();
        await LocalFileStorage.ValidateUploadContentAsync(stream, ext, ct);
        var storageKey = await _fileStorage.SaveAsync(stream, ext, ct);

        try
        {
            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
            var originalFileName = Path.GetFileName(file.FileName);
            var entity = new StoredFile
            {
                Id = Guid.CreateVersion7(),
                StorageKey = storageKey,
                OriginalFileName = originalFileName,
                ContentType = safeContentType,
                SizeBytes = file.Length,
                OwnerId = userId,
                Status = "Active",
                CreatedAtUtc = utcNow,
                ExpiresAtUtc = utcNow.AddDays(30)
            };

            _dbContext.Files.Add(entity);
            _auditWriter.Stage(
                userId,
                (await HttpContext.RequestServices.GetRequiredService<EnterpriseAdmin.Api.Modules.Permissions.Services.IAuthorizationScopeService>()
                    .GetCurrentUserContextAsync(userId, ct)).DisplayName,
                "files.upload",
                "StoredFile",
                entity.Id.ToString(),
                "Success",
                HttpContext.TraceIdentifier,
                new Dictionary<string, object?>
                {
                    ["fileId"] = entity.Id,
                    ["fileName"] = originalFileName,
                    ["sizeBytes"] = entity.SizeBytes
                });
            await _dbContext.SaveChangesAsync(ct);

            var dto = new StoredFileDto(entity.Id, entity.OriginalFileName, entity.ContentType, entity.SizeBytes, entity.CreatedAtUtc);
            return Created($"/api/v1/files/{entity.Id}/download", dto);
        }
        catch
        {
            try
            {
                await _fileStorage.DeleteAsync(storageKey, CancellationToken.None);
            }
            catch
            {
                // Best-effort cleanup to avoid orphan files on DB failure
            }
            throw;
        }
    }

    [HttpGet("{id:guid}/download")]
    public async Task<IActionResult> Download(Guid id, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var file = await _dbContext.Files.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id, ct);

        // Job-generated export files MUST be downloaded via /api/v1/jobs/{jobId}/result
        // so export permission revocation, scope narrowing, expiry, and audit controls cannot be bypassed.
        if (file is null
            || file.OwnerId != userId
            || string.Equals(file.RelatedResourceType, "Job", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(file.Status, "Active", StringComparison.OrdinalIgnoreCase)
            || (file.ExpiresAtUtc.HasValue && file.ExpiresAtUtc.Value <= _timeProvider.GetUtcNow().UtcDateTime))
        {
            throw ApiException.NotFound("FILE_NOT_FOUND", "文件不存在或无权下载");
        }

        var stream = await _fileStorage.OpenReadAsync(file.StorageKey, ct)
            ?? throw ApiException.NotFound("FILE_CONTENT_MISSING", "文件内容已过期或不存在");

        Response.Headers.CacheControl = "no-store, private";
        return File(stream, file.ContentType, file.OriginalFileName);
    }
}
