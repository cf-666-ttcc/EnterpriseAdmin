using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Common.Identity;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Dtos;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Organization;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Jobs.Services;

public sealed class FileCenterService
{
    public const int RecycleRetentionHours = 24;
    public const int GeneralRetentionHours = 30 * 24;
    public const int StagingRetentionHours = FileStorageRetention.StagingHours;

    private static readonly HashSet<string> PreviewableContentTypes =
        new(["image/png", "image/jpeg", "application/pdf"], StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> AvatarExtensions =
        new([".png", ".jpg", ".jpeg"], StringComparer.OrdinalIgnoreCase);

    private readonly AppDbContext _dbContext;
    private readonly IAuthorizationScopeService _authScope;
    private readonly IUserDirectoryReader _users;
    private readonly IAuditWriter _auditWriter;
    private readonly IFileStorage? _fileStorage;
    private readonly TimeProvider _timeProvider;

    private readonly Dictionary<string, FilePurpose> _purposes;

    public FileCenterService(
        AppDbContext dbContext,
        IAuthorizationScopeService authScope,
        IUserDirectoryReader users,
        IAuditWriter auditWriter,
        IEnumerable<FilePurpose> purposes,
        IFileStorage? fileStorage = null,
        TimeProvider? timeProvider = null)
    {
        _purposes = purposes.Concat([
            new FilePurpose(FilePurpose.General, "通用文件", null, GeneralRetentionHours, true),
            new FilePurpose(FilePurpose.Avatar, "个人头像", [".jpeg", ".jpg", ".png"], StagingRetentionHours, true)
        ]).ToDictionary(p => p.Code, StringComparer.Ordinal);
        _dbContext = dbContext;
        _authScope = authScope;
        _users = users;
        _auditWriter = auditWriter;
        _fileStorage = fileStorage;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }


    public static bool IsPreviewableContentType(string contentType) =>
        PreviewableContentTypes.Contains(contentType);

    public FilePurposesResponseDto GetPurposes()
    {
        var maxGeneral = _fileStorage?.MaxUploadSizeBytes ?? LocalFileStorage.MaxUploadBytes;
        return new FilePurposesResponseDto(_fileStorage is not null, _purposes.Values
            .OrderByDescending(p => p.Code == FilePurpose.General)
            .Select(p => new FilePurposeSpecDto(p.Code, p.Label,
                p.Code == FilePurpose.Avatar ? Math.Min(maxGeneral, FilePurpose.MaxAvatarBytes) : maxGeneral,
                p.Extensions ?? LocalFileStorage.AllowedExtensions.OrderBy(e => e, StringComparer.OrdinalIgnoreCase).ToArray(),
                p.RetentionHours)).ToList());
    }

    public FilePurpose GetPurpose(string code) => _purposes.TryGetValue(code, out var purpose) ? purpose
        : throw ApiException.BadRequest("INVALID_FILE_PURPOSE", $"不支持的文件用途：{code}");

    public bool AllowsOwnerDownload(string code) => _purposes.TryGetValue(code, out var purpose) && purpose.AllowOwnerDownload;

    public async Task<string> GetActorDisplayNameAsync(Guid userId, CancellationToken ct) =>
        (await _authScope.GetCurrentUserContextAsync(userId, ct)).DisplayName;

    public async Task<StoredFileDto> UploadAsync(
        FileUploadCommand command,
        Stream content,
        CancellationToken ct)
    {
        if (_fileStorage is null)
        {
            throw ApiException.Conflict("FILE_STORAGE_DISABLED", "当前环境未启用文件服务，无法上传文件");
        }

        var normalizedPurpose = string.IsNullOrWhiteSpace(command.Purpose)
            ? FilePurpose.General
            : command.Purpose.Trim().ToLowerInvariant();
        var spec = GetPurpose(normalizedPurpose);
        var originalFileName = LocalFileStorage.ValidateFileNameLength(command.FileName);
        var extension = Path.GetExtension(originalFileName);
        if (spec.Extensions is not null
            && spec.ExtensionError is not null
            && !spec.Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            throw ApiException.BadRequest(spec.ExtensionError, spec.ExtensionMessage!);
        }

        string safeContentType;
        if (normalizedPurpose == FilePurpose.Avatar)
        {
            if (command.SizeBytes <= 0)
            {
                throw ApiException.BadRequest("FILE_EMPTY", "上传文件不能为空");
            }

            var avatarLimit = Math.Min(_fileStorage.MaxUploadSizeBytes, FilePurpose.MaxAvatarBytes);
            if (command.SizeBytes > avatarLimit)
            {
                throw new ApiException(
                    StatusCodes.Status413PayloadTooLarge,
                    "FILE_TOO_LARGE",
                    $"头像文件超过 {LocalFileStorage.FormatLimitText(avatarLimit)} 上限");
            }
            if (string.IsNullOrWhiteSpace(extension) || !AvatarExtensions.Contains(extension))
            {
                throw new ApiException(
                    StatusCodes.Status415UnsupportedMediaType,
                    "UNSUPPORTED_MEDIA_TYPE",
                    "头像仅支持 PNG、JPG、JPEG 图片格式");
            }

            safeContentType = LocalFileStorage.AllowedExtensionsWithContentType[extension];
        }
        else
        {
            safeContentType = LocalFileStorage.ValidateUpload(
                new FileUploadValidation(originalFileName, command.SizeBytes, _fileStorage.MaxUploadSizeBytes));
        }

        await LocalFileStorage.ValidateUploadContentAsync(content, extension, ct);
        var storageKey = _fileStorage.CreateKey(extension);
        await _fileStorage.WriteAsync(storageKey, content, ct);

        try
        {
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var entity = new StoredFile
            {
                Id = Guid.CreateVersion7(),
                StorageKey = storageKey,
                OriginalFileName = originalFileName,
                ContentType = safeContentType,
                SizeBytes = command.SizeBytes,
                OwnerId = command.UserId,
                Purpose = normalizedPurpose,
                Status = "Active",
                CreatedAtUtc = now,
                ExpiresAtUtc = now.AddHours(spec.RetentionHours)
            };

            _dbContext.Files.Add(entity);
            _auditWriter.Stage(new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                command.UserId,
                await GetActorDisplayNameAsync(command.UserId, ct),
                "files.upload",
                "StoredFile",
                entity.Id.ToString(),
                "Success",
                command.TraceId,
                new Dictionary<string, object?>
                {
                    ["fileId"] = entity.Id,
                    ["fileName"] = originalFileName,
                    ["sizeBytes"] = entity.SizeBytes
                }));
            await _dbContext.SaveChangesAsync(ct);

            return new StoredFileDto(
                entity.Id,
                entity.OriginalFileName,
                entity.ContentType,
                entity.SizeBytes,
                entity.CreatedAtUtc,
                entity.Purpose);
        }
        catch
        {
            try
            {
                await _fileStorage.DeleteAsync(storageKey, CancellationToken.None);
            }
            catch
            {
                // Best-effort cleanup to avoid orphan files on database failure.
            }
            throw;
        }
    }

    public async Task<OpenedFileContent> OpenPreviewAsync(FileAccessQuery query, CancellationToken ct)
    {
        if (_fileStorage is null)
        {
            throw ApiException.Conflict("FILE_STORAGE_DISABLED", "当前环境未启用文件服务，无法预览文件");
        }

        var file = await _dbContext.Files.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == query.FileId, ct);
        if (file is null
            || !AllowsOwnerDownload(file.Purpose)
            || string.Equals(file.RelatedResourceType, "Job", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(file.Status, "Active", StringComparison.OrdinalIgnoreCase)
            || (file.ExpiresAtUtc.HasValue && file.ExpiresAtUtc.Value <= _timeProvider.GetUtcNow().UtcDateTime))
        {
            throw ApiException.NotFound("FILE_NOT_FOUND", "文件不存在或已过期");
        }

        var isOwner = file.OwnerId == query.UserId;
        var canPreviewAvatar = !isOwner && await CanPreviewAvatarAsync(
            new AvatarPreviewQuery(query.UserId, file.Id), ct);
        if (!isOwner && !canPreviewAvatar)
        {
            throw ApiException.NotFound("FILE_NOT_FOUND", "文件不存在或无权预览");
        }
        if (!IsPreviewableContentType(file.ContentType))
        {
            throw new ApiException(
                StatusCodes.Status415UnsupportedMediaType,
                "FILE_PREVIEW_UNSUPPORTED",
                "该文件格式不支持在线预览，请下载查看");
        }

        var stream = await _fileStorage.OpenReadAsync(file.StorageKey, ct)
            ?? throw ApiException.NotFound("FILE_CONTENT_MISSING", "文件内容已过期或不存在");
        return new OpenedFileContent(stream, file.ContentType);
    }

    public async Task<OpenedFileContent> OpenDownloadAsync(FileAccessQuery query, CancellationToken ct)
    {
        if (_fileStorage is null)
        {
            throw ApiException.Conflict("FILE_STORAGE_DISABLED", "当前环境未启用文件服务，无法下载文件");
        }

        var file = await _dbContext.Files.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == query.FileId, ct);
        if (file is null
            || file.OwnerId != query.UserId
            || !AllowsOwnerDownload(file.Purpose)
            || string.Equals(file.RelatedResourceType, "Job", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(file.Status, "Active", StringComparison.OrdinalIgnoreCase)
            || (file.ExpiresAtUtc.HasValue && file.ExpiresAtUtc.Value <= _timeProvider.GetUtcNow().UtcDateTime))
        {
            throw ApiException.NotFound("FILE_NOT_FOUND", "文件不存在或无权下载");
        }

        var stream = await _fileStorage.OpenReadAsync(file.StorageKey, ct)
            ?? throw ApiException.NotFound("FILE_CONTENT_MISSING", "文件内容已过期或不存在");
        return new OpenedFileContent(stream, file.ContentType, file.OriginalFileName);
    }

    [AllowUnscopedQuery("Previewing another user's active avatar checks target user's department against the viewer's users.read EffectiveDataScope.")]
    public async Task<bool> CanPreviewAvatarAsync(AvatarPreviewQuery query, CancellationToken ct)
    {
        var viewerUserId = query.ViewerUserId;
        var fileId = query.FileId;
        var resourceId = await _dbContext.FileLinks
            .AsNoTracking()
            .Where(l => l.FileId == fileId && l.ResourceType == "UserAvatar" && l.Purpose == FilePurpose.Avatar)
            .Select(l => l.ResourceId)
            .FirstOrDefaultAsync(ct);

        if (string.IsNullOrWhiteSpace(resourceId) || !Guid.TryParse(resourceId, out var targetUserId))
        {
            return false;
        }

        if (targetUserId == viewerUserId)
        {
            return true;
        }

        var viewer = await _authScope.GetCurrentUserContextAsync(viewerUserId, ct);
        if (!viewer.Grants.Any(g => string.Equals(g.PermissionCode, OrganizationModule.UsersRead, StringComparison.Ordinal)))
        {
            return false;
        }

        var scope = ScopeEvaluator.EvaluateForOperation(
            OrganizationModule.UsersRead,
            viewer.DepartmentId,
            viewer.Grants,
            viewer.AllDepartments);
        if (!scope.HasPermission)
        {
            return false;
        }

        var target = await _users.FindAsync(targetUserId, ct);

        return target is not null && scope.CanAccess(viewerUserId, target.Id, target.DepartmentId ?? Guid.Empty);
    }

    private static DateTime NormalizeToUtc(DateTime dt) => dt.Kind switch
    {
        DateTimeKind.Utc => dt,
        DateTimeKind.Local => dt.ToUniversalTime(),
        _ => DateTime.SpecifyKind(dt, DateTimeKind.Utc)
    };

    private static string NormalizeStatusFilter(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "active" => "Active",
        "deleted" => "Deleted",
        "expired" => "Expired",
        "missing" => "Missing",
        _ => raw.Trim()
    };

    public async Task<PagedResult<FileListItemDto>> ListMineAsync(
        FileListCommand command,
        CancellationToken ct)
    {
        var userId = command.UserId;
        var filters = command.Filters;
        var (p, ps) = PaginationHelper.Normalize(filters.Page, filters.PageSize);
        var query = _dbContext.Files
            .AsNoTracking()
            .Where(f => f.OwnerId == userId && (f.RelatedResourceType == null || f.RelatedResourceType != "Job"));

        if (!string.IsNullOrWhiteSpace(filters.Keyword))
        {
            var kw = SearchPattern.ContainsLiteral(filters.Keyword.Trim());
            query = query.Where(f => EF.Functions.ILike(f.OriginalFileName, kw, "!"));
        }

        if (!string.IsNullOrWhiteSpace(filters.Purpose))
        {
            var normalized = filters.Purpose.Trim().ToLowerInvariant();
            query = query.Where(f => f.Purpose == normalized);
        }

        if (!string.IsNullOrWhiteSpace(filters.ContentType))
        {
            var ctFilter = SearchPattern.ContainsLiteral(filters.ContentType.Trim());
            query = query.Where(f => EF.Functions.ILike(f.ContentType, ctFilter, "!"));
        }

        if (!string.IsNullOrWhiteSpace(filters.Status))
        {
            var normalizedStatus = NormalizeStatusFilter(filters.Status);
            query = query.Where(f => f.Status == normalizedStatus);
        }

        if (filters.MinSizeBytes.HasValue)
        {
            query = query.Where(f => f.SizeBytes >= filters.MinSizeBytes.Value);
        }

        if (filters.MaxSizeBytes.HasValue)
        {
            query = query.Where(f => f.SizeBytes <= filters.MaxSizeBytes.Value);
        }

        DateTime? fromNormalized = filters.FromUtc.HasValue ? NormalizeToUtc(filters.FromUtc.Value) : null;
        DateTime? toNormalized = filters.ToUtc.HasValue ? NormalizeToUtc(filters.ToUtc.Value) : null;
        if (fromNormalized.HasValue && toNormalized.HasValue && fromNormalized.Value > toNormalized.Value)
        {
            throw ApiException.BadRequest("INVALID_DATE_RANGE", "开始时间不能晚于结束时间");
        }

        if (fromNormalized.HasValue)
        {
            query = query.Where(f => f.CreatedAtUtc >= fromNormalized.Value);
        }

        if (toNormalized.HasValue)
        {
            query = query.Where(f => f.CreatedAtUtc < toNormalized.Value);
        }

        var total = await query.CountAsync(ct);
        var rows = await query
            .OrderByDescending(f => f.CreatedAtUtc)
            .ThenByDescending(f => f.Id)
            .Skip((p - 1) * ps)
            .Take(ps)
            .ToListAsync(ct);

        if (rows.Count == 0)
        {
            return new PagedResult<FileListItemDto>([], p, ps, total);
        }

        var ids = rows.Select(r => r.Id).ToList();
        var links = await _dbContext.FileLinks
            .AsNoTracking()
            .Where(l => ids.Contains(l.FileId))
            .OrderByDescending(l => l.CreatedAtUtc)
            .Select(l => new
            {
                l.FileId,
                Dto = new FileLinkSummaryDto(l.Id, l.ResourceType, l.ResourceId, l.Purpose, l.CreatedAtUtc)
            })
            .ToListAsync(ct);

        var linkLookup = links.ToLookup(x => x.FileId, x => x.Dto);
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

        var items = rows.Select(f => MapFile(f, linkLookup[f.Id].ToList(), utcNow)).ToList();
        return new PagedResult<FileListItemDto>(items, p, ps, total);
    }

    public async Task DeleteMineAsync(UserFileCommand command, CancellationToken ct)
    {
        var userId = command.UserId;
        var id = command.FileId;
        var traceId = command.TraceId;
        var actor = await _authScope.GetCurrentUserContextAsync(userId, ct);

        await PostgresRetry.ExecuteSerializableAsync(_dbContext, async token =>
        {
            var file = await _dbContext.Files.FirstOrDefaultAsync(f => f.Id == id, token);
            if (file is null
                || file.OwnerId != userId
                || string.Equals(file.RelatedResourceType, "Job", StringComparison.OrdinalIgnoreCase))
            {
                throw ApiException.NotFound("FILE_NOT_FOUND", "文件不存在或无权操作");
            }

            if (string.Equals(file.Status, "Deleted", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (!string.Equals(file.Status, "Active", StringComparison.OrdinalIgnoreCase))
            {
                throw ApiException.Conflict("FILE_STATE_INVALID", $"当前文件状态（{file.Status}）不可删除");
            }

            var linkCount = await _dbContext.FileLinks.AsNoTracking().CountAsync(l => l.FileId == id, token);
            if (linkCount > 0)
            {
                throw ApiException.Conflict("FILE_IN_USE", $"该文件仍存在 {linkCount} 处有效引用，请先解除引用后再删除");
            }

            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
            file.Status = "Deleted";
            file.DeletedAtUtc = utcNow;
            file.DeletedById = userId;
            file.ExpiresAtUtc = utcNow.AddHours(RecycleRetentionHours);

            _auditWriter.Stage(
                new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                    userId,
                    actor.DisplayName,
                    "files.delete",
                    "StoredFile",
                    file.Id.ToString(),
                    "Success",
                    traceId,
                    new Dictionary<string, object?>
                    {
                        ["fileId"] = file.Id,
                        ["fileName"] = file.OriginalFileName,
                        ["sizeBytes"] = file.SizeBytes
                    }
                )
            );

            await _dbContext.SaveChangesAsync(token);
        }, ct);
    }

    public async Task<FileListItemDto> RestoreMineAsync(UserFileCommand command, CancellationToken ct)
    {
        var userId = command.UserId;
        var id = command.FileId;
        var traceId = command.TraceId;
        if (_fileStorage is null)
        {
            throw ApiException.Conflict("FILE_STORAGE_DISABLED", "当前环境未启用文件服务，无法恢复文件");
        }

        var actor = await _authScope.GetCurrentUserContextAsync(userId, ct);

        var restored = await PostgresRetry.ExecuteSerializableAsync<FileListItemDto?>(_dbContext, async token =>
        {
            var file = await _dbContext.Files.FirstOrDefaultAsync(f => f.Id == id, token);
            if (file is null
                || file.OwnerId != userId
                || string.Equals(file.RelatedResourceType, "Job", StringComparison.OrdinalIgnoreCase))
            {
                throw ApiException.NotFound("FILE_NOT_FOUND", "文件不存在或无权操作");
            }

            if (!string.Equals(file.Status, "Deleted", StringComparison.OrdinalIgnoreCase))
            {
                throw ApiException.Conflict("FILE_NOT_DELETED", "仅回收站中的已删除文件可执行恢复操作");
            }

            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
            if (file.ExpiresAtUtc.HasValue && file.ExpiresAtUtc.Value <= utcNow)
            {
                throw ApiException.Conflict("FILE_EXPIRED", "该文件已超过回收站保留期限，无法恢复");
            }

            bool contentExists;
            await using (var stream = await _fileStorage.OpenReadAsync(file.StorageKey, token))
            {
                contentExists = stream is not null;
            }

            if (!contentExists)
            {
                file.Status = "Missing";
                _auditWriter.Stage(
                    new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                        userId,
                        actor.DisplayName,
                        "files.restore",
                        "StoredFile",
                        file.Id.ToString(),
                        "Failed",
                        traceId,
                        new Dictionary<string, object?>
                        {
                            ["fileId"] = file.Id,
                            ["fileName"] = file.OriginalFileName,
                            ["sizeBytes"] = file.SizeBytes
                        }
                    )
                );
                await _dbContext.SaveChangesAsync(token);
                // Return null so the serializable transaction commits the Missing status and failed audit before throwing 409.
                return null;
            }

            file.Status = "Active";
            file.DeletedAtUtc = null;
            file.DeletedById = null;
            file.ExpiresAtUtc = utcNow.AddHours(GetPurpose(file.Purpose).RetentionHours);

            _auditWriter.Stage(
                new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                    userId,
                    actor.DisplayName,
                    "files.restore",
                    "StoredFile",
                    file.Id.ToString(),
                    "Success",
                    traceId,
                    new Dictionary<string, object?>
                    {
                        ["fileId"] = file.Id,
                        ["fileName"] = file.OriginalFileName,
                        ["sizeBytes"] = file.SizeBytes
                    }
                )
            );

            await _dbContext.SaveChangesAsync(token);

            var links = await _dbContext.FileLinks
                .AsNoTracking()
                .Where(l => l.FileId == id)
                .Select(l => new FileLinkSummaryDto(l.Id, l.ResourceType, l.ResourceId, l.Purpose, l.CreatedAtUtc))
                .ToListAsync(token);

            return MapFile(file, links, utcNow);
        }, ct);

        return restored ?? throw ApiException.Conflict("FILE_CONTENT_MISSING", "物理文件内容已丢失，无法恢复，已标记为不可用");
    }

    public async Task<FileStorageStatsDto> GetStatsAsync(Guid userId, CancellationToken ct)
    {
        await _authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, JobsModule.FilesManage), ct);
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

        var grouped = await _dbContext.Files
            .AsNoTracking()
            .GroupBy(f => f.Status)
            .Select(g => new { Status = g.Key, Count = g.Count(), Bytes = g.Sum(x => x.SizeBytes) })
            .ToListAsync(ct);

        var byStatus = grouped.ToDictionary(x => x.Status, StringComparer.OrdinalIgnoreCase);
        var linkedCount = await _dbContext.FileLinks
            .AsNoTracking()
            .Select(l => l.FileId)
            .Distinct()
            .CountAsync(ct);

        var pendingCleanupCount = await _dbContext.Files
            .AsNoTracking()
            .CountAsync(f => (f.Status == "Active" || f.Status == "Deleted")
                && f.ExpiresAtUtc != null
                && f.ExpiresAtUtc <= utcNow
                && !_dbContext.FileLinks.Any(l => l.FileId == f.Id), ct);

        return new FileStorageStatsDto(
            FileStorageEnabled: _fileStorage is not null,
            ActiveBytes: byStatus.TryGetValue("Active", out var active) ? active.Bytes : 0,
            ActiveCount: active?.Count ?? 0,
            LinkedCount: linkedCount,
            DeletedCount: byStatus.TryGetValue("Deleted", out var deleted) ? deleted.Count : 0,
            ExpiredCount: byStatus.TryGetValue("Expired", out var expired) ? expired.Count : 0,
            MissingCount: byStatus.TryGetValue("Missing", out var missing) ? missing.Count : 0,
            PendingCleanupCount: pendingCleanupCount);
    }

    private FileListItemDto MapFile(StoredFile file, List<FileLinkSummaryDto> links, DateTime utcNow)
    {
        var isActive = string.Equals(file.Status, "Active", StringComparison.OrdinalIgnoreCase);
        var notExpired = !file.ExpiresAtUtc.HasValue || file.ExpiresAtUtc.Value > utcNow;
        var canDownload = isActive && notExpired && AllowsOwnerDownload(file.Purpose) &&
            !string.Equals(file.RelatedResourceType, "Job", StringComparison.OrdinalIgnoreCase);
        return new FileListItemDto(
            file.Id,
            file.OriginalFileName,
            file.ContentType,
            file.SizeBytes,
            file.Purpose,
            file.Status,
            canDownload && IsPreviewableContentType(file.ContentType),
            canDownload,
            links.Count,
            links,
            file.CreatedAtUtc,
            file.ExpiresAtUtc,
            file.DeletedAtUtc);
    }
}
