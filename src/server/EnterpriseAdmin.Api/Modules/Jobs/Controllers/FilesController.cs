using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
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
[Route("api/v1/files")]
[Authorize]
public sealed class FilesController : ControllerBase
{
    private readonly AppDbContext _dbContext;
    private readonly IFileStorage _fileStorage;

    public FilesController(AppDbContext dbContext, IFileStorage fileStorage)
    {
        _dbContext = dbContext;
        _fileStorage = fileStorage;
    }

    [HttpPost]
    [RequestSizeLimit(LocalFileStorage.MaxUploadBytes)]
    public async Task<ActionResult<StoredFileDto>> Upload(IFormFile file, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        LocalFileStorage.ValidateUpload(file.FileName, file.Length);

        var ext = Path.GetExtension(file.FileName);
        await using var stream = file.OpenReadStream();
        var storageKey = await _fileStorage.SaveAsync(stream, ext, ct);

        var entity = new StoredFile
        {
            Id = Guid.NewGuid(),
            StorageKey = storageKey,
            OriginalFileName = Path.GetFileName(file.FileName),
            ContentType = string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType,
            SizeBytes = file.Length,
            OwnerId = userId,
            CreatedAtUtc = DateTime.UtcNow
        };

        _dbContext.Files.Add(entity);
        await _dbContext.SaveChangesAsync(ct);

        var dto = new StoredFileDto(entity.Id, entity.OriginalFileName, entity.ContentType, entity.SizeBytes, entity.CreatedAtUtc);
        return Created($"/api/v1/files/{entity.Id}/download", dto);
    }

    [HttpGet("{id:guid}/download")]
    public async Task<IActionResult> Download(Guid id, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var file = await _dbContext.Files.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id, ct);

        if (file is null || file.OwnerId != userId)
        {
            throw ApiException.NotFound("FILE_NOT_FOUND", "文件不存在或无权下载");
        }

        var stream = await _fileStorage.OpenReadAsync(file.StorageKey, ct)
            ?? throw ApiException.NotFound("FILE_CONTENT_MISSING", "文件内容已过期或不存在");

        Response.Headers.CacheControl = "no-store, private";
        return File(stream, file.ContentType, file.OriginalFileName);
    }
}
