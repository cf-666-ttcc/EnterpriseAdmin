using System.Text.Json;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Jobs.Services;

/// <summary>
/// Lease-based PostgreSQL background worker for asynchronous export/import jobs.
/// Safely no-ops if the database is temporarily unavailable.
/// </summary>
public sealed class JobWorkerService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<JobWorkerService> _logger;

    public JobWorkerService(IServiceScopeFactory scopeFactory, ILogger<JobWorkerService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessNextJobAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "JobWorker polling skipped (database may be unavailable).");
            }

            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        }
    }

    private async Task ProcessNextJobAsync(CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (!await db.Database.CanConnectAsync(ct))
        {
            return;
        }

        var utcNow = DateTime.UtcNow;
        var job = await db.Jobs
            .Where(j => (j.Status == BackgroundJobStatus.Pending || (j.Status == BackgroundJobStatus.Running && j.LeaseUntilUtc < utcNow))
                        && j.Attempts < j.MaxAttempts)
            .OrderBy(j => j.CreatedAtUtc)
            .FirstOrDefaultAsync(ct);

        if (job is null)
        {
            return;
        }

        job.Status = BackgroundJobStatus.Running;
        job.Attempts += 1;
        job.LeaseUntilUtc = utcNow.AddMinutes(5);
        job.UpdatedAtUtc = utcNow;
        await db.SaveChangesAsync(ct);

        try
        {
            if (job.JobType == "ExpenseExport")
            {
                await ExecuteExpenseExportAsync(scope.ServiceProvider, db, job, ct);
            }
            else if (job.JobType == "ExpenseImport")
            {
                await ExecuteExpenseImportAsync(scope.ServiceProvider, db, job, ct);
            }

            job.Status = BackgroundJobStatus.Succeeded;
            job.Progress = 100;
            job.LeaseUntilUtc = null;
            job.UpdatedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            job.ErrorMessage = ex.Message.Length > 950 ? ex.Message[..950] : ex.Message;
            job.Status = job.Attempts >= job.MaxAttempts ? BackgroundJobStatus.Failed : BackgroundJobStatus.Pending;
            job.LeaseUntilUtc = null;
            job.UpdatedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
        }
    }

    private static async Task ExecuteExpenseExportAsync(
        IServiceProvider sp, AppDbContext db, BackgroundJob job, CancellationToken ct)
    {
        var authScope = sp.GetRequiredService<IAuthorizationScopeService>();
        var fileStorage = sp.GetRequiredService<IFileStorage>();
        var auditWriter = sp.GetRequiredService<IAuditWriter>();

        // Re-check current permissions at execution time (read ∩ export)
        var ctx = await authScope.GetCurrentUserContextAsync(job.OwnerId, ct);
        var readScope = ScopeEvaluator.EvaluateForOperation(PermissionCatalog.ExpensesRead, ctx.DepartmentId, ctx.Grants, ctx.AllDepartments);
        var exportScope = ScopeEvaluator.EvaluateForOperation(PermissionCatalog.ExpensesExport, ctx.DepartmentId, ctx.Grants, ctx.AllDepartments);
        var effective = ScopeEvaluator.Intersect(readScope, exportScope, ctx.DepartmentId);

        if (!effective.HasPermission)
        {
            throw new InvalidOperationException("导出权限已被撤销，拒绝生成导出文件。");
        }

        var query = authScope.ApplyExpenseScope(
            db.ExpenseRequests.AsNoTracking().Include(e => e.Applicant).Include(e => e.DepartmentSnapshot),
            job.OwnerId,
            effective);

        var items = await query.OrderByDescending(e => e.CreatedAtUtc).Take(5000).ToListAsync(ct);
        var lines = new List<string>(items.Count + 1)
        {
            CsvSecurityHelper.BuildRow("ID", "申请人", "部门", "金额", "币种", "状态", "事由", "创建时间(UTC)")
        };

        foreach (var e in items)
        {
            lines.Add(CsvSecurityHelper.BuildRow(
                e.Id.ToString(),
                e.Applicant?.DisplayName,
                e.DepartmentSnapshot?.Name,
                MoneyValidator.FormatAmount(e.Amount),
                e.Currency,
                e.Status.ToString(),
                e.Reason,
                e.CreatedAtUtc.ToString("O")));
        }

        var bytes = CsvSecurityHelper.BuildUtf8Csv(lines);
        using var ms = new MemoryStream(bytes);
        var storageKey = await fileStorage.SaveAsync(ms, ".csv", ct);

        var storedFile = new StoredFile
        {
            Id = Guid.NewGuid(),
            StorageKey = storageKey,
            OriginalFileName = $"expenses-export-{DateTime.UtcNow:yyyyMMddHHmmss}.csv",
            ContentType = "text/csv; charset=utf-8",
            SizeBytes = bytes.Length,
            OwnerId = job.OwnerId,
            RelatedResourceType = "Job",
            RelatedResourceId = job.Id.ToString(),
            CreatedAtUtc = DateTime.UtcNow,
            ExpiresAtUtc = DateTime.UtcNow.AddDays(7)
        };

        db.Files.Add(storedFile);
        job.ResultFileId = storedFile.Id;
        auditWriter.Stage(job.OwnerId, ctx.DisplayName, "expenses.export", "BackgroundJob", job.Id.ToString(), "Success", job.Id.ToString());
    }

    private static async Task ExecuteExpenseImportAsync(
        IServiceProvider sp, AppDbContext db, BackgroundJob job, CancellationToken ct)
    {
        var authScope = sp.GetRequiredService<IAuthorizationScopeService>();
        var ctx = await authScope.GetCurrentUserContextAsync(job.OwnerId, ct);
        if (!ctx.DepartmentId.HasValue)
        {
            throw new InvalidOperationException("导入用户缺少主部门。");
        }

        var rows = string.IsNullOrWhiteSpace(job.PayloadJson)
            ? []
            : JsonSerializer.Deserialize<List<ExpenseImportRowPayload>>(job.PayloadJson) ?? [];

        var utcNow = DateTime.UtcNow;
        foreach (var row in rows)
        {
            var marker = $"[IMP:{job.Id:N}:{row.RowNumber}]";
            var fullReason = $"{marker} {row.Reason}";
            var exists = await db.ExpenseRequests.AnyAsync(e => e.ApplicantId == job.OwnerId && e.Reason == fullReason, ct);
            if (exists)
            {
                continue;
            }

            db.ExpenseRequests.Add(new ExpenseRequest
            {
                Id = Guid.NewGuid(),
                ApplicantId = job.OwnerId,
                DepartmentIdSnapshot = ctx.DepartmentId.Value,
                Amount = MoneyValidator.ParseAndValidateAmount(row.Amount),
                Currency = MoneyValidator.ValidateCurrency(row.Currency),
                Reason = fullReason.Length > 1000 ? fullReason[..1000] : fullReason,
                Status = ExpenseStatus.Draft,
                RowVersion = Guid.NewGuid(),
                CreatedAtUtc = utcNow,
                UpdatedAtUtc = utcNow
            });
        }
    }
}

public sealed record ExpenseImportRowPayload(int RowNumber, string Amount, string Currency, string Reason);
