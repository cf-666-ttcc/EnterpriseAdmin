using System.Text.Json;
using EnterpriseAdmin.Api.Common.OpenApi;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using AppJob = EnterpriseAdmin.Api.Modules.Jobs.Entities.BackgroundJob;

namespace EnterpriseAdmin.Api.Modules.Expenses.Jobs;

public sealed record ExpenseImportRowPayload(
    int RowNumber,
    string Amount,
    [property: OpenApiStringEnum("CNY", "USD", "EUR")] string Currency,
    string Reason);

internal sealed class ExpenseImportJob(
    AppDbContext db,
    JobExecutionHelper runner,
    IAuthorizationScopeService authScope,
    IAuditWriter auditWriter,
    TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    public const string JobType = "ExpenseImport";

    [Queue("heavy")]
    public Task RunAsync(Guid jobId, CancellationToken ct) =>
        runner.RunAsync(jobId, ExecuteAsync, ct);

    [AllowUnscopedQuery("Job-scoped import deduplication by ImportJobId for job owner")]
    internal async Task<JobFile?> ExecuteAsync(AppJob job, CancellationToken ct)
    {
        var (ctx, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(job.OwnerId, ExpensesModule.Create), ct);
        if (!ctx.DepartmentId.HasValue)
        {
            throw new PermanentJobException("导入用户缺少主部门。");
        }

        var rows = JsonSerializer.Deserialize<List<ExpenseImportRowPayload>>(job.PayloadJson!);
        if (rows is not { Count: > 0 } || rows.DistinctBy(row => row.RowNumber).Count() != rows.Count)
        {
            throw new PermanentJobException("导入数据为空或行号重复，请检查原始批次。");
        }

        var importedRows = await db.ExpenseRequests
            .IgnoreQueryFilters([QueryFilterNames.SoftDelete])
            .Where(e => e.ImportJobId == job.Id)
            .Select(e => e.ImportRowNumber!.Value)
            .ToHashSetAsync(ct);
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var createdCount = 0;

        foreach (var row in rows)
        {
            if (string.IsNullOrWhiteSpace(row.Reason))
            {
                throw new PermanentJobException($"第 {row.RowNumber} 行事由不能为空。");
            }

            if (importedRows.Contains(row.RowNumber))
            {
                continue;
            }

            var expenseId = Guid.CreateVersion7();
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
                Id = Guid.CreateVersion7(),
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
            var auditTraceId = !string.IsNullOrWhiteSpace(job.CorrelationId) ? job.CorrelationId : job.Id.ToString();
            auditWriter.Stage(
                new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                    job.OwnerId,
                    ctx.DisplayName,
                    "expenses.import",
                    "BackgroundJob",
                    job.Id.ToString(),
                    "Success",
                    auditTraceId,
                    new Dictionary<string, object?>
                    {
                        ["jobType"] = job.JobType,
                        ["departmentId"] = ctx.DepartmentId.Value
                    }
                )
            );
        }

        return null;
    }
}
