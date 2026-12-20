using System.Diagnostics;
using EnterpriseAdmin.Api.Common.Configuration;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Entities;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Dtos;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.Api.Modules.Jobs.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/files")]
[Authorize]
[ModuleOwner("files")]
public sealed class FilesController : ControllerBase
{
    private static readonly HashSet<string> AvatarExtensions =
        new([".png", ".jpg", ".jpeg"], StringComparer.OrdinalIgnoreCase);

    private readonly AppDbContext _dbContext;
    private readonly IFileStorage? _fileStorage;
    private readonly IAuditWriter _auditWriter;
    private readonly FileCenterService _fileCenter;
    private readonly TimeProvider _timeProvider;
    private readonly IStructuredLogWriter? _structuredLogWriter;

    public FilesController(
        AppDbContext dbContext,
        IAuditWriter auditWriter,
        FileCenterService fileCenter,
        IFileStorage? fileStorage = null,
        TimeProvider? timeProvider = null,
        IStructuredLogWriter? structuredLogWriter = null)
    {
        _dbContext = dbContext;
        _auditWriter = auditWriter;
        _fileCenter = fileCenter;
        _fileStorage = fileStorage;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _structuredLogWriter = structuredLogWriter;
    }

    [HttpGet("purposes")]
    public ActionResult<FilePurposesResponseDto> GetPurposes()
    {
        return Ok(_fileCenter.GetPurposes());
    }

    [HttpGet("stats")]
    [RequirePermission(JobsModule.FilesManage)]
    public async Task<ActionResult<FileStorageStatsDto>> GetStats(CancellationToken ct)
    {
        return Ok(await _fileCenter.GetStatsAsync(User.GetRequiredUserId(), ct));
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<FileListItemDto>>> ListMine(
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromQuery] string? keyword,
        [FromQuery] string? purpose,
        [FromQuery] string? contentType,
        [FromQuery] string? status,
        [FromQuery] long? minSizeBytes,
        [FromQuery] long? maxSizeBytes,
        [FromQuery] DateTime? fromUtc,
        [FromQuery] DateTime? toUtc,
        CancellationToken ct)
    {
        return Ok(await _fileCenter.ListMineAsync(
            User.GetRequiredUserId(),
            page,
            pageSize,
            keyword,
            purpose,
            contentType,
            status,
            minSizeBytes,
            maxSizeBytes,
            fromUtc,
            toUtc,
            ct));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await _fileCenter.DeleteMineAsync(User.GetRequiredUserId(), id, HttpContext.TraceIdentifier, ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/restore")]
    public async Task<ActionResult<FileListItemDto>> Restore(Guid id, CancellationToken ct)
    {
        return Ok(await _fileCenter.RestoreMineAsync(User.GetRequiredUserId(), id, HttpContext.TraceIdentifier, ct));
    }

    [HttpPost]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("import")]
    [TypeFilter(typeof(UploadRequestSizeLimitFilter))]
    public async Task<ActionResult<StoredFileDto>> Upload(
        IFormFile file,
        CancellationToken ct,
        [FromQuery] string? purpose = null)
    {
        if (_fileStorage is null)
        {
            throw ApiException.Conflict("FILE_STORAGE_DISABLED", "当前环境未启用文件服务，无法上传文件");
        }

        var userId = User.GetRequiredUserId();
        var normalizedPurpose = string.IsNullOrWhiteSpace(purpose)
            ? FilePurpose.General
            : purpose.Trim().ToLowerInvariant();

        var spec = _fileCenter.GetPurpose(normalizedPurpose);
        var originalFileName = LocalFileStorage.ValidateFileNameLength(file.FileName);
        string safeContentType;
        var ext = Path.GetExtension(originalFileName);
        if (spec.Extensions != null && spec.ExtensionError != null && !spec.Extensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
            throw ApiException.BadRequest(spec.ExtensionError, spec.ExtensionMessage!);
        if (normalizedPurpose == FilePurpose.Avatar)
        {
            if (file.Length <= 0)
            {
                throw ApiException.BadRequest("FILE_EMPTY", "上传文件不能为空");
            }
            var avatarLimit = Math.Min(_fileStorage.MaxUploadSizeBytes, FilePurpose.MaxAvatarBytes);
            if (file.Length > avatarLimit)
            {
                throw new ApiException(
                    StatusCodes.Status413PayloadTooLarge,
                    "FILE_TOO_LARGE",
                    $"头像文件超过 {LocalFileStorage.FormatLimitText(avatarLimit)} 上限");
            }
            if (string.IsNullOrWhiteSpace(ext) || !AvatarExtensions.Contains(ext))
            {
                throw new ApiException(
                    StatusCodes.Status415UnsupportedMediaType,
                    "UNSUPPORTED_MEDIA_TYPE",
                    "头像仅支持 PNG、JPG、JPEG 图片格式");
            }
            safeContentType = LocalFileStorage.AllowedExtensionsWithContentType[ext];
        }
        else
        {
            safeContentType = LocalFileStorage.ValidateUpload(originalFileName, file.Length, _fileStorage.MaxUploadSizeBytes);
        }

        await using var stream = file.OpenReadStream();
        await LocalFileStorage.ValidateUploadContentAsync(stream, ext, ct);
        var storageKey = _fileStorage.CreateKey(ext);
        await _fileStorage.WriteAsync(storageKey, stream, ct);

        try
        {
            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
            var expiresAtUtc = utcNow.AddHours(spec.RetentionHours);
            var entity = new StoredFile
            {
                Id = Guid.CreateVersion7(),
                StorageKey = storageKey,
                OriginalFileName = originalFileName,
                ContentType = safeContentType,
                SizeBytes = file.Length,
                OwnerId = userId,
                Purpose = normalizedPurpose,
                Status = "Active",
                CreatedAtUtc = utcNow,
                ExpiresAtUtc = expiresAtUtc
            };

            var actorName = await _fileCenter.GetActorDisplayNameAsync(userId, ct);
            _dbContext.Files.Add(entity);
            _auditWriter.Stage(
                userId,
                actorName,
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

            _structuredLogWriter?.EnqueueFile(new FileLog
            {
                Id = Guid.CreateVersion7(),
                FileId = entity.Id,
                OriginalFileName = entity.OriginalFileName,
                StorageKey = entity.StorageKey,
                ContentType = entity.ContentType,
                SizeBytes = entity.SizeBytes,
                Purpose = entity.Purpose,
                Action = FileLogActions.Upload,
                Outcome = FileLogOutcomes.Success,
                ActorId = userId,
                ActorName = actorName,
                TraceId = HttpContext.TraceIdentifier,
                CreatedAtUtc = utcNow
            });

            var dto = new StoredFileDto(entity.Id, entity.OriginalFileName, entity.ContentType, entity.SizeBytes, entity.CreatedAtUtc, entity.Purpose);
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

    [HttpGet("{id:guid}/preview")]
    public async Task<IActionResult> Preview(Guid id, CancellationToken ct)
    {
        if (_fileStorage is null)
        {
            throw ApiException.Conflict("FILE_STORAGE_DISABLED", "当前环境未启用文件服务，无法预览文件");
        }

        var userId = User.GetRequiredUserId();
        var file = await _dbContext.Files.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id, ct);
        if (file is null
            || !_fileCenter.AllowsOwnerDownload(file.Purpose)
            || string.Equals(file.RelatedResourceType, "Job", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(file.Status, "Active", StringComparison.OrdinalIgnoreCase)
            || (file.ExpiresAtUtc.HasValue && file.ExpiresAtUtc.Value <= _timeProvider.GetUtcNow().UtcDateTime))
        {
            throw ApiException.NotFound("FILE_NOT_FOUND", "文件不存在或已过期");
        }

        var isOwner = file.OwnerId == userId;
        var canPreviewAvatar = !isOwner && await _fileCenter.CanPreviewAvatarAsync(userId, file.Id, ct);

        if (!isOwner && !canPreviewAvatar)
        {
            throw ApiException.NotFound("FILE_NOT_FOUND", "文件不存在或无权预览");
        }

        if (!FileCenterService.IsPreviewableContentType(file.ContentType))
        {
            throw new ApiException(StatusCodes.Status415UnsupportedMediaType, "FILE_PREVIEW_UNSUPPORTED", "该文件格式不支持在线预览，请下载查看");
        }

        var start = Stopwatch.GetTimestamp();
        var stream = await _fileStorage.OpenReadAsync(file.StorageKey, ct)
            ?? throw ApiException.NotFound("FILE_CONTENT_MISSING", "文件内容已过期或不存在");

        _structuredLogWriter?.EnqueueFile(new FileLog
        {
            Id = Guid.CreateVersion7(),
            FileId = file.Id,
            OriginalFileName = file.OriginalFileName,
            StorageKey = file.StorageKey,
            ContentType = file.ContentType,
            SizeBytes = file.SizeBytes,
            Purpose = file.Purpose,
            Action = FileLogActions.Preview,
            Outcome = FileLogOutcomes.Success,
            DurationMs = (long)Math.Round(Stopwatch.GetElapsedTime(start).TotalMilliseconds),
            ActorId = userId,
            TraceId = HttpContext.TraceIdentifier,
            CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime
        });

        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers.CacheControl = "private, no-cache";
        return File(stream, file.ContentType);
    }

    [HttpGet("{id:guid}/download")]
    public async Task<IActionResult> Download(Guid id, CancellationToken ct)
    {
        if (_fileStorage is null)
        {
            throw ApiException.Conflict("FILE_STORAGE_DISABLED", "当前环境未启用文件服务，无法下载文件");
        }

        var userId = User.GetRequiredUserId();
        var file = await _dbContext.Files.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id, ct);

        // Job-generated export files MUST be downloaded via /api/v1/jobs/{jobId}/result
        // so export permission revocation, scope narrowing, expiry, and audit controls cannot be bypassed.
        if (file is null
            || file.OwnerId != userId
            || !_fileCenter.AllowsOwnerDownload(file.Purpose)
            || string.Equals(file.RelatedResourceType, "Job", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(file.Status, "Active", StringComparison.OrdinalIgnoreCase)
            || (file.ExpiresAtUtc.HasValue && file.ExpiresAtUtc.Value <= _timeProvider.GetUtcNow().UtcDateTime))
        {
            throw ApiException.NotFound("FILE_NOT_FOUND", "文件不存在或无权下载");
        }

        var start = Stopwatch.GetTimestamp();
        var stream = await _fileStorage.OpenReadAsync(file.StorageKey, ct)
            ?? throw ApiException.NotFound("FILE_CONTENT_MISSING", "文件内容已过期或不存在");

        _structuredLogWriter?.EnqueueFile(new FileLog
        {
            Id = Guid.CreateVersion7(),
            FileId = file.Id,
            OriginalFileName = file.OriginalFileName,
            StorageKey = file.StorageKey,
            ContentType = file.ContentType,
            SizeBytes = file.SizeBytes,
            Purpose = file.Purpose,
            Action = FileLogActions.Download,
            Outcome = FileLogOutcomes.Success,
            DurationMs = (long)Math.Round(Stopwatch.GetElapsedTime(start).TotalMilliseconds),
            ActorId = userId,
            TraceId = HttpContext.TraceIdentifier,
            CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime
        });

        Response.Headers.CacheControl = "no-store, private";
        return File(stream, file.ContentType, file.OriginalFileName);
    }
}

/// <summary>
/// Dynamically sets Kestrel's MaxRequestBodySize for file uploads using configured Limits:MaxUploadFileBytes
/// plus multipart framing headroom so exact-limit L-byte uploads succeed and runtime config overrides take effect.
/// </summary>
public sealed class UploadRequestSizeLimitFilter(IOptions<LimitsOptions> limitsOptions) : IResourceFilter, IOrderedFilter
{
    // Match ASP.NET Core RequestSizeLimitFilter order (runs before FormValueProvider / model binding)
    public int Order => 900;

    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        var feature = context.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (feature is not null && !feature.IsReadOnly)
        {
            feature.MaxRequestBodySize = limitsOptions.Value.EffectiveUploadRequestBodyLimitBytes;
        }
    }

    public void OnResourceExecuted(ResourceExecutedContext context)
    {
    }
}
