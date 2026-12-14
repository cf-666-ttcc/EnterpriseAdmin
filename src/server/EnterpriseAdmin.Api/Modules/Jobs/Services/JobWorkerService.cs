using System.Text.Json;
using EnterpriseAdmin.Api.Common.Configuration;
using EnterpriseAdmin.Api.Common.Observability;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.Api.Modules.Jobs.Services;

public static class JobPayloadSerializer
{
    public static ExpenseExportJobPayload? TryParseExportPayload(string? payloadJson)
    {
        if (string.IsNullOrWhiteSpace(payloadJson))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<ExpenseExportJobPayload>(payloadJson);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>
/// Single-instance-first PostgreSQL background worker with atomic lease claiming, optimistic concurrency,
/// exponential retry backoff, and safe dirty-context rollback on failures.
/// </summary>
public sealed class JobWorkerService : BackgroundService
{
    private static readonly SemaphoreSlim ExecutionGate = new(1, 1);
    private static readonly TimeSpan CleanupInterval = TimeSpan.FromMinutes(10);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly AppMetrics _metrics;
    private readonly ILogger<JobWorkerService> _logger;
    private readonly ExportsOptions _exportsOptions;
    private DateTime _lastCleanupUtc = DateTime.MinValue;

    public JobWorkerService(
        IServiceScopeFactory scopeFactory,
        AppMetrics metrics,
        ILogger<JobWorkerService> logger,
        IOptions<ExportsOptions>? exportsOptions = null)
    {
        _scopeFactory = scopeFactory;
        _metrics = metrics;
        _logger = logger;
        _exportsOptions = exportsOptions?.Value ?? new ExportsOptions();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var processedAny = false;
            try
            {
                // Drain queued jobs consecutively without artificial 5s delay between jobs
                while (!stoppingToken.IsCancellationRequested && await ProcessNextJobAsync(stoppingToken))
                {
                    processedAny = true;
                }

                if (DateTime.UtcNow - _lastCleanupUtc >= CleanupInterval)
                {
                    await RunExpiredFileCleanupAsync(stoppingToken);
                    _lastCleanupUtc = DateTime.UtcNow;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "JobWorker polling skipped (database may be unavailable).");
            }

            if (!processedAny)
            {
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task RunExpiredFileCleanupAsync(CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (!await db.Database.CanConnectAsync(ct))
        {
            return;
        }

        var fileStorage = scope.ServiceProvider.GetRequiredService<IFileStorage>();
        var cleaned = await CleanupExpiredFilesAsync(db, fileStorage, DateTime.UtcNow, ct, _logger);
        if (cleaned > 0)
        {
            _logger.LogInformation("Cleaned up {Count} expired private files.", cleaned);
        }
    }

    /// <summary>
    /// Deletes physical files past ExpiresAtUtc and marks their metadata rows as Expired.
    /// Skips individually locked files instead of aborting the batch or leaving partial state.
    /// </summary>
    public static async Task<int> CleanupExpiredFilesAsync(
        AppDbContext db,
        IFileStorage fileStorage,
        DateTime utcNow,
        CancellationToken ct,
        ILogger? logger = null)
    {
        var expiredFiles = await db.Files
            .Where(f => f.Status == "Active" && f.ExpiresAtUtc != null && f.ExpiresAtUtc <= utcNow)
            .OrderBy(f => f.ExpiresAtUtc)
            .Take(50)
            .ToListAsync(ct);

        if (expiredFiles.Count == 0)
        {
            return 0;
        }

        var cleanedCount = 0;
        foreach (var file in expiredFiles)
        {
            try
            {
                await fileStorage.DeleteAsync(file.StorageKey, ct);
                file.Status = "Expired";
                cleanedCount++;
            }
            catch (IOException ex)
            {
                // File may currently be open for download (especially on Windows); retry on next sweep
                logger?.LogWarning(ex, "Skipped locked expired file {FileId} ({StorageKey}).", file.Id, file.StorageKey);
            }
        }

        if (cleanedCount > 0)
        {
            await db.SaveChangesAsync(ct);
        }
        return cleanedCount;
    }

    /// <summary>
    /// Atomically claims the next eligible job (respecting retry backoff and expired running leases).
    /// Uses conditional UPDATE with RowVersion rotation on relational databases so overlapping workers cannot double-claim.
    /// </summary>
    public static async Task<BackgroundJob?> TryClaimNextJobAsync(
        AppDbContext db, DateTime utcNow, AppMetrics metrics, CancellationToken ct)
    {
        // A worker may have stopped after claiming its final attempt. Invalidate its lease before retry.
        if (db.Database.IsRelational())
        {
            // RETURNING counts only transitions won by this poll, even with concurrent workers.
            var expiredTypes = await db.Database.SqlQuery<string>($"""
                UPDATE jobs SET "Status" = {(int)BackgroundJobStatus.Failed},
                    "ErrorMessage" = '最后一次执行已超时，请手动重试。',
                    "LeaseUntilUtc" = NULL, "RowVersion" = gen_random_uuid(), "UpdatedAtUtc" = {utcNow}
                WHERE "Status" = {(int)BackgroundJobStatus.Running}
                  AND "LeaseUntilUtc" <= {utcNow} AND "Attempts" >= "MaxAttempts"
                RETURNING "JobType" AS "Value"
                """).ToListAsync(ct);
            foreach (var jobType in expiredTypes)
            {
                metrics.RecordJobFailed(jobType);
            }
        }

        var candidate = await db.Jobs
            .AsNoTracking()
            .Where(j => ((j.Status == BackgroundJobStatus.Pending && (j.LeaseUntilUtc == null || j.LeaseUntilUtc <= utcNow))
                         || (j.Status == BackgroundJobStatus.Running && j.LeaseUntilUtc <= utcNow))
                        && j.Attempts < j.MaxAttempts)
            .OrderBy(j => j.CreatedAtUtc)
            .ThenBy(j => j.Id)
            .FirstOrDefaultAsync(ct);

        if (candidate is null)
        {
            return null;
        }

        var leaseUntil = utcNow.AddMinutes(5);
        var nextVersion = Guid.NewGuid();

        if (db.Database.IsRelational())
        {
            var claimed = await db.Jobs
                .Where(j => j.Id == candidate.Id
                            && j.Attempts == candidate.Attempts
                            && j.RowVersion == candidate.RowVersion
                            && ((j.Status == BackgroundJobStatus.Pending && (j.LeaseUntilUtc == null || j.LeaseUntilUtc <= utcNow))
                                || (j.Status == BackgroundJobStatus.Running && j.LeaseUntilUtc <= utcNow)))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(j => j.Status, BackgroundJobStatus.Running)
                    .SetProperty(j => j.Attempts, j => j.Attempts + 1)
                    .SetProperty(j => j.LeaseUntilUtc, leaseUntil)
                    .SetProperty(j => j.RowVersion, nextVersion)
                    .SetProperty(j => j.UpdatedAtUtc, utcNow), ct);

            if (claimed == 0)
            {
                return null;
            }

            // Detach any previously tracked instance so EF Core identity resolution materializes
            // the fresh database row updated by ExecuteUpdateAsync (Attempts, LeaseUntilUtc, RowVersion).
            var localEntry = db.ChangeTracker.Entries<BackgroundJob>()
                .FirstOrDefault(e => e.Entity.Id == candidate.Id);
            if (localEntry is not null)
            {
                localEntry.State = EntityState.Detached;
            }

            return await db.Jobs.FirstOrDefaultAsync(j => j.Id == candidate.Id && j.RowVersion == nextVersion, ct);
        }

        var tracked = await db.Jobs.FirstOrDefaultAsync(j => j.Id == candidate.Id, ct);
        if (tracked is null)
        {
            return null;
        }

        tracked.Status = BackgroundJobStatus.Running;
        tracked.Attempts += 1;
        tracked.LeaseUntilUtc = leaseUntil;
        tracked.RowVersion = nextVersion;
        tracked.UpdatedAtUtc = utcNow;
        await db.SaveChangesAsync(ct);
        return tracked;
    }

    internal async Task<bool> ProcessNextJobAsync(CancellationToken ct)
    {
        await ExecutionGate.WaitAsync(ct);
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (!await db.Database.CanConnectAsync(ct))
            {
                return false;
            }

            var utcNow = DateTime.UtcNow;
            var pendingCount = await db.Jobs
                .AsNoTracking()
                .CountAsync(j => j.Status == BackgroundJobStatus.Pending && j.Attempts < j.MaxAttempts, ct);
            _metrics.SetQueueBacklog(pendingCount);

            var job = await TryClaimNextJobAsync(db, utcNow, _metrics, ct);
            if (job is null)
            {
                return false;
            }

            var jobId = job.Id;
            var jobType = job.JobType;
            var claimedRowVersion = job.RowVersion;
            string? createdStorageKey = null;

            try
            {
                if (job.JobType == "ExpenseExport")
                {
                    createdStorageKey = await ExecuteExpenseExportAsync(scope.ServiceProvider, db, job, _exportsOptions, ct);
                }
                else if (job.JobType == "ExpenseImport")
                {
                    await ExecuteExpenseImportAsync(scope.ServiceProvider, db, job, ct);
                }
                else
                {
                    throw new InvalidOperationException($"不支持的后台任务类型：{job.JobType}");
                }

                job.ErrorMessage = null;
                job.Status = BackgroundJobStatus.Succeeded;
                job.Progress = 100;
                job.LeaseUntilUtc = null;
                job.RowVersion = Guid.NewGuid();
                job.UpdatedAtUtc = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
                _metrics.RecordJobCompleted(jobType);
            }
            catch (Exception ex)
            {
                // Clean up any physical file written before a failed DB commit
                if (!string.IsNullOrWhiteSpace(createdStorageKey))
                {
                    try
                    {
                        var fileStorage = scope.ServiceProvider.GetRequiredService<IFileStorage>();
                        await fileStorage.DeleteAsync(createdStorageKey, CancellationToken.None);
                    }
                    catch (Exception cleanupEx)
                    {
                        _logger.LogWarning(cleanupEx, "Failed to clean up orphan export file {StorageKey}.", createdStorageKey);
                    }
                }

                // Clear dirty ChangeTracker so partial imported rows or failing entities are NEVER committed on error
                db.ChangeTracker.Clear();

                var freshJob = await db.Jobs.FirstOrDefaultAsync(j => j.Id == jobId && j.RowVersion == claimedRowVersion, ct);
                if (freshJob is null)
                {
                    _logger.LogWarning("Job {JobId} lease was taken over by another worker; skipping error state write.", jobId);
                    return true;
                }

                var failedAt = DateTime.UtcNow;
                freshJob.ErrorMessage = ex.Message.Length > 950 ? ex.Message[..950] : ex.Message;
                if (ex is ExportLimitExceededException || freshJob.Attempts >= freshJob.MaxAttempts)
                {
                    freshJob.Status = BackgroundJobStatus.Failed;
                    freshJob.LeaseUntilUtc = null;
                }
                else
                {
                    freshJob.Status = BackgroundJobStatus.Pending;
                    // Exponential backoff (20s, 40s, 80s... capped at 5m) stored in LeaseUntilUtc as next-eligible time
                    var backoffSeconds = Math.Min(300, 10 * (1 << Math.Min(freshJob.Attempts, 5)));
                    freshJob.LeaseUntilUtc = failedAt.AddSeconds(backoffSeconds);
                }

                freshJob.RowVersion = Guid.NewGuid();
                freshJob.UpdatedAtUtc = failedAt;
                await db.SaveChangesAsync(ct);
                if (freshJob.Status == BackgroundJobStatus.Failed)
                {
                    _metrics.RecordJobFailed(jobType);
                }
            }

            return true;
        }
        finally
        {
            ExecutionGate.Release();
        }
    }

    private sealed class ExportLimitExceededException(int limit)
        : Exception($"导出结果超过 {limit} 行，请缩小筛选范围后重新导出。");

    private static async Task<string> ExecuteExpenseExportAsync(
        IServiceProvider sp,
        AppDbContext db,
        BackgroundJob job,
        ExportsOptions exportsOptions,
        CancellationToken ct)
    {
        var authScope = sp.GetRequiredService<IAuthorizationScopeService>();
        var fileStorage = sp.GetRequiredService<IFileStorage>();
        var auditWriter = sp.GetRequiredService<IAuditWriter>();

        // Re-check current permissions at execution time (read ∩ export)
        var (ctx, effective) = await authScope.EvaluateExpenseExportScopeAsync(job.OwnerId, ct);
        if (!effective.HasPermission)
        {
            throw new InvalidOperationException("导出权限已被撤销，拒绝生成导出文件。");
        }

        var exportPayload = JobPayloadSerializer.TryParseExportPayload(job.PayloadJson);

        // Persist the actual effective scope snapshot used during export for download-time narrowing checks
        job.PayloadJson = JsonSerializer.Serialize(new ExpenseExportJobPayload(
            exportPayload?.Status,
            exportPayload?.MineOnly,
            exportPayload?.Keyword,
            effective.ToSnapshot()));

        var query = authScope.ApplyExpenseScope(
            db.ExpenseRequests.AsNoTracking(),
            job.OwnerId,
            effective);

        if (exportPayload?.MineOnly == true)
        {
            query = query.Where(e => e.ApplicantId == job.OwnerId);
        }

        if (!string.IsNullOrWhiteSpace(exportPayload?.Status)
            && Enum.TryParse<ExpenseStatus>(exportPayload.Status, ignoreCase: true, out var statusFilter)
            && Enum.IsDefined(statusFilter))
        {
            query = query.Where(e => e.Status == statusFilter);
        }

        if (!string.IsNullOrWhiteSpace(exportPayload?.Keyword))
        {
            var kw = exportPayload.Keyword.Trim();
            query = query.Where(e => e.Reason.Contains(kw) || e.Applicant.DisplayName.Contains(kw));
        }

        var maxRows = Math.Clamp(exportsOptions.MaxRows, 100, 50000);
        // Project only required columns (never pull sensitive ApplicationUser columns like PasswordHash)
        var items = await query
            .OrderByDescending(e => e.CreatedAtUtc)
            .ThenByDescending(e => e.Id)
            .Take(maxRows + 1)
            .Select(e => new
            {
                e.Id,
                ApplicantName = e.Applicant.DisplayName,
                DepartmentName = e.DepartmentSnapshot.Name,
                e.Amount,
                e.Currency,
                e.Status,
                e.Reason,
                e.CreatedAtUtc
            })
            .ToListAsync(ct);

        if (items.Count > maxRows)
        {
            throw new ExportLimitExceededException(maxRows);
        }

        IEnumerable<string> GenerateRows()
        {
            yield return CsvSecurityHelper.BuildRow("ID", "申请人", "部门", "金额", "币种", "状态", "事由", "创建时间(UTC)");
            foreach (var e in items)
            {
                yield return CsvSecurityHelper.BuildRow(
                    e.Id.ToString(),
                    e.ApplicantName,
                    e.DepartmentName,
                    MoneyValidator.FormatAmount(e.Amount),
                    e.Currency,
                    e.Status.ToString(),
                    e.Reason,
                    e.CreatedAtUtc.ToString("O"));
            }
        }

        using var ms = new MemoryStream();
        CsvSecurityHelper.WriteUtf8Csv(ms, GenerateRows());
        var sizeBytes = ms.Length;
        ms.Position = 0;

        var storageKey = await fileStorage.SaveAsync(ms, ".csv", ct);

        // Respect configurable ExportRetentionDays setting (aligned with SystemSettingValidator: 1-30 days)
        var defaultRetention = Math.Clamp(exportsOptions.RetentionDays, 1, 30);
        var retentionSetting = await db.SystemSettings
            .AsNoTracking()
            .Where(s => s.Key == "ExportRetentionDays")
            .Select(s => s.Value)
            .FirstOrDefaultAsync(ct);
        var retentionDays = int.TryParse(retentionSetting, out var parsedDays) && parsedDays is >= 1 and <= 30
            ? parsedDays
            : defaultRetention;

        var storedFile = new StoredFile
        {
            Id = Guid.NewGuid(),
            StorageKey = storageKey,
            OriginalFileName = $"expenses-export-{DateTime.UtcNow:yyyyMMddHHmmss}.csv",
            ContentType = "text/csv; charset=utf-8",
            SizeBytes = sizeBytes,
            OwnerId = job.OwnerId,
            RelatedResourceType = "Job",
            RelatedResourceId = job.Id.ToString(),
            Status = "Active",
            CreatedAtUtc = DateTime.UtcNow,
            ExpiresAtUtc = DateTime.UtcNow.AddDays(retentionDays)
        };

        db.Files.Add(storedFile);
        job.ResultFileId = storedFile.Id;
        auditWriter.Stage(job.OwnerId, ctx.DisplayName, "expenses.export", "BackgroundJob", job.Id.ToString(), "Success", job.Id.ToString(),
            new Dictionary<string, object?> { ["fileId"] = storedFile.Id, ["jobType"] = job.JobType });
        return storageKey;
    }

    private static async Task ExecuteExpenseImportAsync(
        IServiceProvider sp, AppDbContext db, BackgroundJob job, CancellationToken ct)
    {
        var authScope = sp.GetRequiredService<IAuthorizationScopeService>();
        var auditWriter = sp.GetRequiredService<IAuditWriter>();

        // Re-verify ExpensesCreate permission at execution time
        var (ctx, _) = await authScope.RequirePermissionWithContextAsync(job.OwnerId, PermissionCatalog.ExpensesCreate, ct);
        if (!ctx.DepartmentId.HasValue)
        {
            throw new InvalidOperationException("导入用户缺少主部门。");
        }

        var rows = JsonSerializer.Deserialize<List<ExpenseImportRowPayload>>(job.PayloadJson!);
        if (rows is not { Count: > 0 } || rows.DistinctBy(row => row.RowNumber).Count() != rows.Count)
        {
            throw new InvalidOperationException("导入数据为空或行号重复，请检查原始批次。");
        }

        var importedRows = await db.ExpenseRequests
            .Where(e => e.ImportJobId == job.Id)
            .Select(e => e.ImportRowNumber!.Value)
            .ToHashSetAsync(ct);
        var utcNow = DateTime.UtcNow;
        var createdCount = 0;

        foreach (var row in rows)
        {
            if (string.IsNullOrWhiteSpace(row.Reason))
            {
                throw new InvalidOperationException($"第 {row.RowNumber} 行事由不能为空。");
            }

            if (importedRows.Contains(row.RowNumber))
            {
                continue;
            }

            var expenseId = Guid.NewGuid();
            db.ExpenseRequests.Add(new ExpenseRequest
            {
                Id = expenseId,
                ApplicantId = job.OwnerId,
                DepartmentIdSnapshot = ctx.DepartmentId.Value,
                Amount = MoneyValidator.ParseAndValidateAmount(row.Amount),
                Currency = MoneyValidator.ValidateCurrency(row.Currency),
                ImportJobId = job.Id,
                ImportRowNumber = row.RowNumber,
                Reason = row.Reason.Trim(),
                Status = ExpenseStatus.Draft,
                RowVersion = Guid.NewGuid(),
                CreatedAtUtc = utcNow,
                UpdatedAtUtc = utcNow
            });

            db.ExpenseActions.Add(new ExpenseAction
            {
                Id = Guid.NewGuid(),
                ExpenseRequestId = expenseId,
                Action = "Created",
                ActorId = job.OwnerId,
                ActorName = ctx.DisplayName,
                Reason = "批量导入创建草稿",
                CreatedAtUtc = utcNow
            });
            createdCount++;
        }

        if (createdCount > 0)
        {
            auditWriter.Stage(job.OwnerId, ctx.DisplayName, "expenses.import", "BackgroundJob", job.Id.ToString(), "Success", job.Id.ToString(),
                new Dictionary<string, object?> { ["jobType"] = job.JobType, ["departmentId"] = ctx.DepartmentId.Value });
        }
    }
}

public sealed record ExpenseImportRowPayload(int RowNumber, string Amount, string Currency, string Reason);

public sealed record ExpenseExportJobPayload(
    string? Status,
    bool? MineOnly,
    string? Keyword,
    ExportScopeSnapshot? ScopeSnapshot);
