using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Entities;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Dtos;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Organization;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Jobs.Services;

public sealed class FileCenterService
{
    public const int RecycleRetentionHours = 24;
    public const int GeneralRetentionHours = 30 * 24;
    public const int StagingRetentionHours = 24;

    private static readonly HashSet<string> PreviewableContentTypes =
        new(["image/png", "image/jpeg", "application/pdf"], StringComparer.OrdinalIgnoreCase);

    private readonly AppDbContext _dbContext;
    private readonly IAuthorizationScopeService _authScope;
    private readonly IAuditWriter _auditWriter;
    private readonly IFileStorage? _fileStorage;
    private readonly TimeProvider _timeProvider;
    private readonly IStructuredLogWriter? _structuredLogWriter;

    private readonly Dictionary<string, FilePurpose> _purposes;

    public FileCenterService(
        AppDbContext dbContext,
        IAuthorizationScopeService authScope,
        IAuditWriter auditWriter,
        IEnumerable<FilePurpose> purposes,
        IFileStorage? fileStorage = null,
        TimeProvider? timeProvider = null,
        IStructuredLogWriter? structuredLogWriter = null)
    {
        _purposes = purposes.Concat([
            new FilePurpose(FilePurpose.General, "通用文件", null, GeneralRetentionHours, true),
            new FilePurpose(FilePurpose.Avatar, "个人头像", [".jpeg", ".jpg", ".png"], StagingRetentionHours, true)
        ]).ToDictionary(p => p.Code, StringComparer.Ordinal);
        _dbContext = dbContext;
        _authScope = authScope;
        _auditWriter = auditWriter;
        _fileStorage = fileStorage;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _structuredLogWriter = structuredLogWriter;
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

    [AllowUnscopedQuery("Previewing another user's active avatar checks target user's department against the viewer's users.read EffectiveDataScope.")]
    public async Task<bool> CanPreviewAvatarAsync(Guid viewerUserId, Guid fileId, CancellationToken ct)
    {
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

        var target = await _dbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == targetUserId)
            .Select(u => new { u.Id, u.DepartmentId })
            .FirstOrDefaultAsync(ct);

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
        Guid userId,
        int? page,
        int? pageSize,
        string? keyword,
        string? purpose,
        string? contentType,
        string? status,
        long? minSizeBytes,
        long? maxSizeBytes,
        DateTime? fromUtc,
        DateTime? toUtc,
        CancellationToken ct)
    {
        var (p, ps) = PaginationHelper.Normalize(page, pageSize);
        var query = _dbContext.Files
            .AsNoTracking()
            .Where(f => f.OwnerId == userId && (f.RelatedResourceType == null || f.RelatedResourceType != "Job"));

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var kw = SearchPattern.ContainsLiteral(keyword.Trim());
            query = query.Where(f => EF.Functions.ILike(f.OriginalFileName, kw, "!"));
        }

        if (!string.IsNullOrWhiteSpace(purpose))
        {
            var normalized = purpose.Trim().ToLowerInvariant();
            query = query.Where(f => f.Purpose == normalized);
        }

        if (!string.IsNullOrWhiteSpace(contentType))
        {
            var ctFilter = SearchPattern.ContainsLiteral(contentType.Trim());
            query = query.Where(f => EF.Functions.ILike(f.ContentType, ctFilter, "!"));
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            var normalizedStatus = NormalizeStatusFilter(status);
            query = query.Where(f => f.Status == normalizedStatus);
        }

        if (minSizeBytes.HasValue)
        {
            query = query.Where(f => f.SizeBytes >= minSizeBytes.Value);
        }

        if (maxSizeBytes.HasValue)
        {
            query = query.Where(f => f.SizeBytes <= maxSizeBytes.Value);
        }

        DateTime? fromNormalized = fromUtc.HasValue ? NormalizeToUtc(fromUtc.Value) : null;
        DateTime? toNormalized = toUtc.HasValue ? NormalizeToUtc(toUtc.Value) : null;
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

    public async Task DeleteMineAsync(Guid userId, Guid id, string traceId, CancellationToken ct)
    {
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
                });

            await _dbContext.SaveChangesAsync(token);

            _structuredLogWriter?.EnqueueFile(new FileLog
            {
                Id = Guid.CreateVersion7(),
                FileId = file.Id,
                OriginalFileName = file.OriginalFileName,
                StorageKey = file.StorageKey,
                ContentType = file.ContentType,
                SizeBytes = file.SizeBytes,
                Purpose = file.Purpose,
                Action = FileLogActions.Delete,
                Outcome = FileLogOutcomes.Success,
                ActorId = userId,
                ActorName = actor.DisplayName,
                TraceId = traceId,
                CreatedAtUtc = utcNow
            });
        }, ct);
    }

    public async Task<FileListItemDto> RestoreMineAsync(Guid userId, Guid id, string traceId, CancellationToken ct)
    {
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
                    });
                await _dbContext.SaveChangesAsync(token);
                _structuredLogWriter?.EnqueueFile(new FileLog
                {
                    Id = Guid.CreateVersion7(),
                    FileId = file.Id,
                    OriginalFileName = file.OriginalFileName,
                    StorageKey = file.StorageKey,
                    ContentType = file.ContentType,
                    SizeBytes = file.SizeBytes,
                    Purpose = file.Purpose,
                    Action = FileLogActions.Restore,
                    Outcome = FileLogOutcomes.Failed,
                    FailureCode = "FILE_CONTENT_MISSING",
                    ActorId = userId,
                    ActorName = actor.DisplayName,
                    TraceId = traceId,
                    CreatedAtUtc = utcNow
                });
                // Return null so the serializable transaction commits the Missing status and failed audit before throwing 409.
                return null;
            }

            file.Status = "Active";
            file.DeletedAtUtc = null;
            file.DeletedById = null;
            file.ExpiresAtUtc = utcNow.AddHours(GetPurpose(file.Purpose).RetentionHours);

            _auditWriter.Stage(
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
                });

            await _dbContext.SaveChangesAsync(token);
            _structuredLogWriter?.EnqueueFile(new FileLog
            {
                Id = Guid.CreateVersion7(),
                FileId = file.Id,
                OriginalFileName = file.OriginalFileName,
                StorageKey = file.StorageKey,
                ContentType = file.ContentType,
                SizeBytes = file.SizeBytes,
                Purpose = file.Purpose,
                Action = FileLogActions.Restore,
                Outcome = FileLogOutcomes.Success,
                ActorId = userId,
                ActorName = actor.DisplayName,
                TraceId = traceId,
                CreatedAtUtc = utcNow
            });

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
        await _authScope.RequirePermissionWithContextAsync(userId, JobsModule.FilesManage, ct);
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
