using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Controllers;
using EnterpriseAdmin.Api.Modules.Jobs.Dtos;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Transfers;
using EnterpriseAdmin.Api.Modules.Transfers.Dtos;
using EnterpriseAdmin.Api.Modules.Transfers.Entities;
using EnterpriseAdmin.Api.Modules.Transfers.Jobs;
using EnterpriseAdmin.Api.Modules.Transfers.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace EnterpriseAdmin.IntegrationTests;

public sealed class PositionTransferTests(ITestOutputHelper output)
{
    private static async Task<ImportPreview> PreviewAsync(HttpClient client, string rows)
    {
        using var content = new MultipartFormDataContent();
        content.Add(new ByteArrayContent(Encoding.UTF8.GetBytes(PositionCsv.Header + "\r\n" + rows)), "file", "test.csv");
        var upload = await client.PostAsync("/api/v1/files?purpose=positions-csv", content);
        var file = await upload.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<StoredFileDto>();
        var response = await client.PostAsJsonAsync("/api/v1/imports/preview", new ImportRequest(file!.Id, "positions-v1"));
        return (await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ImportPreview>())!;
    }

    private static async Task<Guid> ConfirmAsync(HttpClient client, ImportPreview preview)
    {
        var response = await client.PostAsJsonAsync($"/api/v1/imports/{preview.Id}/confirm",
            new ConfirmImport(preview.FileId, preview.Version, preview.Digest));
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var job = (await response.Content.ReadFromJsonAsync<EnqueuedJobResponse>())!;
        Assert.Equal(job.StatusUrl, response.Headers.Location?.OriginalString);
        return job.JobId;
    }

    private static async Task<(HttpClient Client, Guid RoleId)> CreateTransferOperatorAsync(PostgresApp app, AppDbContext db)
    {
        var utcNow = DateTime.UtcNow;
        var hqId = await db.Departments.Where(d => d.Code == "HQ").Select(d => d.Id).SingleAsync();
        Guid roleId;
        using (var scope = app.Services.CreateScope())
        {
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var role = await SeedData.EnsureRoleAsync(roleManager, "TransferOperator", "岗位流转专员", false, utcNow);
            roleId = role.Id;
            foreach (var code in new[] { "positions.read", "positions.manage", "positions.import", "positions.export" })
            {
                await SeedData.EnsureGrantAsync(db, roleId, code, DataScopeType.Company, false);
            }
            await db.SaveChangesAsync();
            await SeedData.EnsureUserAsync(
                userManager,
                "transfer.op",
                "岗位流转专员",
                "transfer.op@example.local",
                hqId,
                app.SeedPassword,
                ["TransferOperator"],
                utcNow);
        }
        return (await app.LoginAsync("transfer.op", app.SeedPassword), roleId);
    }

    [PostgresFact]
    public async Task F06AB_T06_Preview_Crash_Recovery_Conflict()
    {
        await using var app = new PostgresApp();
        await using var db = app.CreateDb();
        var (client, opRoleId) = await CreateTransferOperatorAsync(app, db);
        using var _ = client;
        var eight = string.Join("\r\n", Enumerable.Range(1, 8).Select(i => $"00{i},\"岗位,{i}\",DEPT-A,{i}"));
        var bad = await PreviewAsync(client, eight + "\r\n009,,DEPT-A,\r\n010,十,UNKNOWN,");
        Assert.Equal((8, 2, 0), (bad.Valid, bad.Invalid, await db.Positions.CountAsync()));
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync($"/api/v1/imports/{bad.Id}/confirm",
            new ConfirmImport(bad.FileId, bad.Version, bad.Digest))).StatusCode);
        var report = await client.PostAsync($"/api/v1/imports/{bad.Id}/errors", null);
        Assert.Equal(HttpStatusCode.Accepted, report.StatusCode);
        var reportJob = (await report.Content.ReadFromJsonAsync<EnqueuedJobResponse>())!;
        Assert.Equal(reportJob.StatusUrl, report.Headers.Location?.OriginalString);
        var reportId = reportJob.JobId;
        using (var scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<PositionsTransferJobs>().RunErrorReportAsync(reportId, default);
        }
        Assert.Contains("departmentCode", await client.GetStringAsync($"/api/v1/jobs/{reportId}/result"), StringComparison.Ordinal);
        var reportFile = await db.Jobs.Where(j => j.Id == reportId).Select(j => j.ResultFileId).SingleAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/files/{reportFile}/download")).StatusCode);
        output.WriteLine($"F06-A preview={bad.Id} valid=8 invalid=2 writes=0 report={reportId}");

        var good = await PreviewAsync(client, eight + "\r\n009,\"九\n号\",DEPT-A,\r\n010,十,DEPT-B,");
        var sameFile = (await (await client.PostAsJsonAsync("/api/v1/imports/preview",
            new ImportRequest(good.FileId, good.Version))).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ImportPreview>())!;
        var confirmations = await Task.WhenAll(ConfirmAsync(client, good), ConfirmAsync(client, good));
        var occupied = await client.PostAsJsonAsync($"/api/v1/imports/{sameFile.Id}/confirm",
            new ConfirmImport(sameFile.FileId, sameFile.Version, sameFile.Digest));
        Assert.Equal(HttpStatusCode.Conflict, occupied.StatusCode);
        Assert.Contains("SOURCE_FILE_IN_USE", await occupied.Content.ReadAsStringAsync());
        Assert.Equal(1, await db.FileLinks.CountAsync(l => l.FileId == good.FileId));
        var jobId = confirmations[0];
        Assert.Equal(jobId, confirmations[1]);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync($"/api/v1/imports/{good.Id}/confirm",
            new ConfirmImport(bad.FileId, good.Version, good.Digest))).StatusCode);

        // Interrupt after SQL writes, before commit, then replay cleanly.
        app.AfterTransactionalSave = context =>
        {
            if (context.ChangeTracker.Entries<Position>().Any())
            {
                Assert.True(context.ChangeTracker.Entries<TransferBatch>().Single().Entity.CompletedAtUtc.HasValue);
                Assert.Equal(10, context.ChangeTracker.Entries<Position>().Count());
                throw new OperationCanceledException("Interrupted before import commit");
            }
        };
        using (var scope = app.Services.CreateScope())
        {
            await Assert.ThrowsAsync<OperationCanceledException>(() =>
                scope.ServiceProvider.GetRequiredService<PositionsTransferJobs>().RunImportAsync(jobId, default));
        }
        app.AfterTransactionalSave = null;
        Assert.False(await db.Set<TransferBatch>().AnyAsync(b => b.Id == good.Id && b.CompletedAtUtc != null));
        Assert.False(await db.DataChangeLogs.AnyAsync(a => a.EntityType == "Position" && a.Operation == "Insert"));
        Assert.True(await db.FileLinks.AnyAsync(l => l.FileId == good.FileId));
        Assert.Equal(0, await db.Positions.CountAsync());
        output.WriteLine($"T06 before commit batch={good.Id} staged=10 completed=0 successAudits=0 sourceLinked=true");

        using (var scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<PositionsTransferJobs>().RunImportAsync(jobId, default);
        }
        var completed = await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == jobId);
        Assert.Equal((BackgroundJobStatus.Succeeded, 10), (completed.Status, await db.Positions.CountAsync()));
        Assert.True(await db.Positions.AnyAsync(p => p.Code == "001" && p.Name == "岗位,1"));
        var positionChanges = await StructuredLogAssertions.WaitForDataChangeLogsAsync(
            db,
            a => a.EntityType == "Position" && a.Operation == "Insert",
            expectedCount: 10);
        Assert.Equal(10, positionChanges.Count);
        var source = await client.GetStringAsync($"/api/v1/jobs/{jobId}/result");
        Assert.Equal(11, source.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        output.WriteLine($"F06-B batch={good.Id} job={jobId} writes=10 dataChanges={positionChanges.Count} file={completed.ResultFileId}\n{source}");

        var late = await PreviewAsync(client, "L1,一,DEPT-A,\nL2,二,DEPT-A,");
        var lateJob = await ConfirmAsync(client, late);
        var dept = await db.Departments.SingleAsync(x => x.Code == "DEPT-A");
        (await client.PostAsJsonAsync("/api/v1/positions", new { code = "L2", name = "并发", departmentId = dept.Id })).EnsureSuccessStatusCode();
        using (var scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<PositionsTransferJobs>().RunImportAsync(lateJob, default);
        }
        var failed = await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == lateJob);
        Assert.Equal(BackgroundJobStatus.Failed, failed.Status);
        Assert.Contains("第 3 行", failed.ErrorMessage, StringComparison.Ordinal);
        Assert.False(await db.Positions.AnyAsync(p => p.Code == "L1"));
        Assert.False(await db.DataChangeLogs.AnyAsync(a => a.EntityType == "Position" && a.SummaryJson.Contains("L1")));
        output.WriteLine($"conflict batch={late.Id} job={lateJob} writes=0 {failed.ErrorMessage}");

        var denied = await PreviewAsync(client, "D1,一,DEPT-A,");
        var deniedJob = await ConfirmAsync(client, denied);
        db.Remove(await db.RolePermissionGrants.SingleAsync(g => g.RoleId == opRoleId && g.PermissionCode == "positions.import"));
        await db.SaveChangesAsync();
        using (var scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<PositionsTransferJobs>().RunImportAsync(deniedJob, default);
        }
        Assert.Equal(BackgroundJobStatus.Failed, (await db.Jobs.SingleAsync(j => j.Id == deniedJob)).Status);
        Assert.False(await db.Positions.AnyAsync(p => p.Code == "D1"));
        output.WriteLine($"revoked batch={denied.Id} job={deniedJob} writes=0");
        Assert.Equal(2, await db.FileLinks.CountAsync(l => l.ResourceType == "TransferBatch"));
        await MaintenanceJobs.CleanupExpiredFilesAsync(db, app.Services.GetRequiredService<IFileStorage>(),
            DateTime.UtcNow.AddDays(2), default, policies: app.Services.GetServices<FailedSourceRetention>());
        Assert.False(await db.FileLinks.AnyAsync(l => l.ResourceType == "TransferBatch"));
        Assert.Equal("Expired", (await db.Files.SingleAsync(f => f.Id == denied.FileId)).Status);
    }

    [PostgresFact]
    public async Task F06AB_T07_SourceLines_Expiry_And_QueuedFile()
    {
        await using var app = new PostgresApp();
        using var client = await app.LoginAsync("sysadmin");
        await using var db = app.CreateDb();
        var blank = await PreviewAsync(client, "\n\nA,\"甲\n乙\",DEPT-A,\n  \nB,,DEPT-A,\n");
        Assert.Equal((1, 1, 7L), (blank.Valid, blank.Invalid, Assert.Single(blank.Errors).Line));
        var changed = await PreviewAsync(client, "002,待替换,DEPT-A,");
        (await client.DeleteAsync($"/api/v1/files/{changed.FileId}")).EnsureSuccessStatusCode();
        var restored = await client.PostAsync($"/api/v1/files/{changed.FileId}/restore", null);
        var file = (await restored.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<FileListItemDto>())!;
        Assert.InRange(file.ExpiresAtUtc!.Value, DateTime.UtcNow.AddHours(23.9), DateTime.UtcNow.AddHours(24.1));
        var wrongVersion = await client.PostAsJsonAsync($"/api/v1/imports/{changed.Id}/confirm",
            new ConfirmImport(changed.FileId, "positions-v2", changed.Digest));
        Assert.Equal(HttpStatusCode.Conflict, wrongVersion.StatusCode);
        var storage = app.Services.GetRequiredService<IFileStorage>();
        var key = await db.Files.Where(f => f.Id == changed.FileId).Select(f => f.StorageKey).SingleAsync();
        await File.WriteAllTextAsync(Path.Combine(Path.GetTempPath(), app.SchemaName, key), PositionCsv.Header + "\n003,新文件,DEPT-A,");
        var differentFile = await client.PostAsJsonAsync($"/api/v1/imports/{changed.Id}/confirm",
            new ConfirmImport(changed.FileId, changed.Version, changed.Digest));
        Assert.Equal(HttpStatusCode.Conflict, differentFile.StatusCode);
        Assert.Contains("PREVIEW_CHANGED", await differentFile.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.False(await db.Jobs.AnyAsync(j => j.JobType == TransfersModule.PositionsImport));
        output.WriteLine($"F06-A batch={changed.Id} restoredHours=24 versionChanged=409 replacedFile=409 queued=0");
        var expired = await PreviewAsync(client, "001,待失效,DEPT-A,");
        await db.Set<TransferBatch>().Where(b => b.Id == expired.Id || b.Id == blank.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.ExpiresAtUtc, DateTime.UtcNow.AddMinutes(-1)));
        var confirm = await client.PostAsJsonAsync($"/api/v1/imports/{expired.Id}/confirm",
            new ConfirmImport(expired.FileId, expired.Version, expired.Digest));
        Assert.Equal(HttpStatusCode.Conflict, confirm.StatusCode);
        var next = await PreviewAsync(client, "001,队列留存,DEPT-A,");
        Assert.False(await db.Set<TransferBatch>().AnyAsync(b => b.Id == expired.Id || b.Id == blank.Id));
        var jobId = await ConfirmAsync(client, next);
        await db.Files.Where(f => f.Id == next.FileId).ExecuteUpdateAsync(s => s.SetProperty(f => f.ExpiresAtUtc, DateTime.UtcNow.AddMinutes(-1)));
        await MaintenanceJobs.CleanupExpiredFilesAsync(db, storage, DateTime.UtcNow, default);
        Assert.True(await db.FileLinks.AnyAsync(l => l.FileId == next.FileId));
        using (var scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<PositionsTransferJobs>().RunImportAsync(jobId, default);
        }
        Assert.Equal(1, await db.Positions.CountAsync());
        var job = await db.Jobs.SingleAsync(j => j.Id == jobId);
        Assert.Equal(BackgroundJobStatus.Succeeded, job.Status);
        await db.Files.Where(f => f.Id == job.ResultFileId).ExecuteUpdateAsync(s => s.SetProperty(f => f.ExpiresAtUtc, DateTime.UtcNow.AddMinutes(-1)));
        await MaintenanceJobs.CleanupExpiredFilesAsync(db, storage, DateTime.UtcNow, default);
        var detail = await client.GetFromJsonAsync<BackgroundJobDto>($"/api/v1/jobs/{jobId}");
        Assert.Equal(("Succeeded", false), (detail!.Status, detail.CanDownloadResult));
        var download = await client.GetAsync($"/api/v1/jobs/{jobId}/result");
        Assert.Equal(HttpStatusCode.NotFound, download.StatusCode);
        Assert.Contains("FILE_EXPIRED", await download.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        output.WriteLine($"F03-C/T07 line=7 expiredPreview=409 queuedSource=retained job={jobId} history={detail.Status} expiredResult=404");
    }

    [PostgresFact]
    public async Task F06AB_Import_RequiresBothDepartmentScopes()
    {
        await using var app = new PostgresApp();
        await using var db = app.CreateDb();
        var (client, opRoleId) = await CreateTransferOperatorAsync(app, db);
        using var _ = client;
        const string rows = "01,范围内,HQ,\n02,范围外,DEPT-A,";
        var queued = await PreviewAsync(client, rows);
        var job = await ConfirmAsync(client, queued);
        var pending = await PreviewAsync(client, rows);
        var grant = await db.RolePermissionGrants.SingleAsync(g => g.RoleId == opRoleId && g.PermissionCode == "positions.manage");
        grant.ScopeType = EnterpriseAdmin.Api.Common.Authorization.DataScopeType.Department;
        await db.SaveChangesAsync();
        var restricted = await PreviewAsync(client, rows);
        Assert.Equal((1, 1, 3L, "departmentCode"), (restricted.Valid, restricted.Invalid,
            Assert.Single(restricted.Errors).Line, restricted.Errors[0].Field));
        var confirm = await client.PostAsJsonAsync($"/api/v1/imports/{pending.Id}/confirm",
            new ConfirmImport(pending.FileId, pending.Version, pending.Digest));
        Assert.Equal(HttpStatusCode.Forbidden, confirm.StatusCode);
        using (var scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<PositionsTransferJobs>().RunImportAsync(job, default);
        }
        var failed = await db.Jobs.SingleAsync(j => j.Id == job);
        Assert.Equal(BackgroundJobStatus.Failed, failed.Status);
        Assert.Contains("第 3 行", failed.ErrorMessage, StringComparison.Ordinal);
        Assert.False(await db.Positions.AnyAsync());
        output.WriteLine($"F06-B reducedManageScope={job} valid=1 invalid=1 confirm=403 execute=Failed writes=0");
    }

    [PostgresFact]
    public async Task F06C_Export_ActualFile_Limits_Revocation()
    {
        await using var app = new PostgresApp();
        await using var db = app.CreateDb();
        var (client, opRoleId) = await CreateTransferOperatorAsync(app, db);
        using var _ = client;
        var dept = await db.Departments.SingleAsync(d => d.Code == "DEPT-A");
        for (var i = 0; i < 101; i++)
            db.Positions.Add(new Position { Id = Guid.CreateVersion7(), DepartmentId = dept.Id, Code = $"P{i:D3}",
                Name = i == 100 ? "other" : "match", IsActive = true, CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow });
        await db.SaveChangesAsync();
        async Task<Guid> ExportAsync(string keyword, int count)
        {
            var response = await client.PostAsJsonAsync("/api/v1/exports", new { mode = "all", keyword });
            Assert.True(response.StatusCode == HttpStatusCode.Accepted,
                $"Expected export to be accepted, got {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
            var queuedJob = (await response.Content.ReadFromJsonAsync<EnqueuedJobResponse>())!;
            Assert.Equal(queuedJob.StatusUrl, response.Headers.Location?.OriginalString);
            var id = queuedJob.JobId;
            using (var scope = app.Services.CreateScope())
            {
                await scope.ServiceProvider.GetRequiredService<PositionsTransferJobs>().RunExportAsync(id, default);
            }
            var job = await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == id);
            output.WriteLine($"F06-C filter={keyword} job={id} file={job.ResultFileId} rows={count} status={job.Status} {job.ErrorMessage}");
            if (count > 100)
            {
                Assert.Equal(BackgroundJobStatus.Failed, job.Status);
                Assert.Null(job.ResultFileId);
                Assert.Contains("缩小", job.ErrorMessage, StringComparison.Ordinal);
            }
            else
            {
                var csv = await client.GetStringAsync($"/api/v1/jobs/{id}/result");
                Assert.Equal(count + 1, csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
                if (count == 1) Assert.Contains("P100,other,DEPT-A,0", csv, StringComparison.Ordinal);
            }
            return id;
        }
        await ExportAsync("absent", 0);
        await ExportAsync("match", 100);
        await ExportAsync("P", 101);
        var fileJob = await ExportAsync("other", 1);
        foreach (var mode in new[] { "page", "selected" })
        {
            var ids = await db.Positions.OrderBy(p => p.Code).Take(mode == "page" ? 2 : 1).Select(p => p.Id).ToArrayAsync();
            var response = await client.PostAsJsonAsync("/api/v1/exports", new { mode, ids, keyword = "match" });
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            var queuedJob = (await response.Content.ReadFromJsonAsync<EnqueuedJobResponse>())!;
            Assert.Equal(queuedJob.StatusUrl, response.Headers.Location?.OriginalString);
            var id = queuedJob.JobId;
            using (var scope = app.Services.CreateScope())
            {
                await scope.ServiceProvider.GetRequiredService<PositionsTransferJobs>().RunExportAsync(id, default);
            }
            var csv = await client.GetStringAsync($"/api/v1/jobs/{id}/result");
            Assert.Equal(ids.Length + 1, csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
            Assert.Contains("P000,match", csv, StringComparison.Ordinal);
            Assert.Equal(mode == "page", csv.Contains("P001,match", StringComparison.Ordinal));
            output.WriteLine($"F06-C mode={mode} job={id} rows={ids.Length}");
        }
        var queued = await client.PostAsJsonAsync("/api/v1/exports", new { mode = "all", keyword = "other" });
        var beforeRevoke = (await queued.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<EnqueuedJobResponse>())!.JobId;
        var grant = await db.RolePermissionGrants.SingleAsync(g => g.RoleId == opRoleId && g.PermissionCode == "positions.export");
        grant.ScopeType = EnterpriseAdmin.Api.Common.Authorization.DataScopeType.Department;
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/v1/jobs/{fileJob}/result")).StatusCode);
        using (var scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<PositionsTransferJobs>().RunExportAsync(beforeRevoke, default);
        }
        var denied = await db.Jobs.SingleAsync(j => j.Id == beforeRevoke);
        Assert.Equal(BackgroundJobStatus.Failed, denied.Status);
        Assert.Null(denied.ResultFileId);
        db.Remove(grant);
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/v1/jobs/{fileJob}/result")).StatusCode);
        output.WriteLine($"F06-C reducedScope={beforeRevoke} execute=Failed download=403 revokedDownload=403");
    }

    [PostgresFact]
    public async Task F06C_ResultAvailabilityTracksEachSnapshotAndCurrentGrant()
    {
        await using var app = new PostgresApp();
        await using var db = app.CreateDb();
        var (client, opRoleId) = await CreateTransferOperatorAsync(app, db);
        using var _ = client;
        var grant = await db.RolePermissionGrants.SingleAsync(g => g.RoleId == opRoleId && g.PermissionCode == "positions.export");
        var departments = await db.Departments.Where(d => d.Code == "DEPT-A" || d.Code == "DEPT-B")
            .OrderBy(d => d.Code).Select(d => d.Id).ToArrayAsync();
        Assert.Equal(2, departments.Length);
        grant.ScopeType = DataScopeType.SpecificDepartments;
        grant.SpecificDepartmentIdsJson = JsonSerializer.Serialize(departments);
        await db.SaveChangesAsync();

        async Task<Guid> ExportAsync()
        {
            var response = await client.PostAsJsonAsync("/api/v1/exports", new { mode = "all" });
            var job = await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<EnqueuedJobResponse>();
            using (var scope = app.Services.CreateScope())
            {
                await scope.ServiceProvider.GetRequiredService<PositionsTransferJobs>().RunExportAsync(job!.JobId, default);
            }
            return job!.JobId;
        }

        var wide = await ExportAsync();
        Assert.True((await client.GetFromJsonAsync<BackgroundJobDto>($"/api/v1/jobs/{wide}"))!.CanDownloadResult);
        grant.SpecificDepartmentIdsJson = JsonSerializer.Serialize(departments[..1]);
        await db.SaveChangesAsync();
        var narrow = await ExportAsync();

        async Task VerifyAsync(bool allowWide, bool allowNarrow)
        {
            var list = await client.GetFromJsonAsync<PagedResult<BackgroundJobDto>>("/api/v1/jobs");
            Assert.Equal(new[] { narrow, wide }, list!.Items.Select(j => j.Id));
            foreach (var (id, allowed) in new[] { (wide, allowWide), (narrow, allowNarrow) })
            {
                var detail = await client.GetFromJsonAsync<BackgroundJobDto>($"/api/v1/jobs/{id}");
                Assert.Equal(allowed, detail!.CanDownloadResult);
                Assert.Equal(allowed, list.Items.Single(j => j.Id == id).CanDownloadResult);
                using var result = await client.GetAsync($"/api/v1/jobs/{id}/result");
                Assert.Equal(allowed ? HttpStatusCode.OK : HttpStatusCode.Forbidden, result.StatusCode);
            }
        }

        await VerifyAsync(false, true);
        db.Remove(grant);
        await db.SaveChangesAsync();
        await VerifyAsync(false, false);
        grant.SpecificDepartmentIdsJson = JsonSerializer.Serialize(departments);
        db.Add(grant);
        await db.SaveChangesAsync();
        await VerifyAsync(true, true);
        var downloadOps = await StructuredLogAssertions.WaitForOperationLogsAsync(
            db,
            op => op.Action == "Jobs.DownloadResult" && op.Outcome == "Success",
            expectedCount: 3);
        Assert.Equal(3, downloadOps.Count);
    }

    [PostgresFact]
    public async Task F06AB_ImportAndErrorResultsLoadSnapshotsOncePerType()
    {
        await using var app = new PostgresApp();
        await using var db = app.CreateDb();
        var (client, opRoleId) = await CreateTransferOperatorAsync(app, db);
        using var _ = client;
        async Task<int> MeasureAsync(int count, bool available)
        {
            var before = app.CommandCount;
            var page = await client.GetFromJsonAsync<PagedResult<BackgroundJobDto>>("/api/v1/jobs");
            Assert.Equal(count, page!.Items.Count);
            Assert.All(page.Items, j => Assert.Equal(available, j.CanDownloadResult));
            return app.CommandCount - before;
        }

        var first = 0;
        for (var i = 1; i <= 3; i++)
        {
            var invalid = await PreviewAsync(client, $"ERR{i},,DEPT-A,");
            var report = await client.PostAsync($"/api/v1/imports/{invalid.Id}/errors", null);
            Assert.True(report.StatusCode == HttpStatusCode.Accepted,
                $"Expected error report to be accepted, got {(int)report.StatusCode}: {await report.Content.ReadAsStringAsync()}");
            var reportId = (await report.Content.ReadFromJsonAsync<EnqueuedJobResponse>())!.JobId;
            var impId = await ConfirmAsync(client, await PreviewAsync(client, $"OK{i},岗位{i},DEPT-A,"));
            using (var scope = app.Services.CreateScope())
            {
                var jobs = scope.ServiceProvider.GetRequiredService<PositionsTransferJobs>();
                await jobs.RunErrorReportAsync(reportId, default);
                await jobs.RunImportAsync(impId, default);
            }
            if (i == 1)
            {
                await MeasureAsync(2, true);
                first = await MeasureAsync(2, true);
            }
        }
        var last = await MeasureAsync(6, true);
        output.WriteLine($"F06-AB jobs list SQL commands two={first} six={last}");
        Assert.True(first > 0);
        // The asynchronous audit writer may flush a batch during exactly one measured request.
        Assert.InRange(Math.Abs(first - last), 0, 1);
        var grant = await db.RolePermissionGrants.SingleAsync(g => g.RoleId == opRoleId && g.PermissionCode == "positions.manage");
        grant.ScopeType = DataScopeType.Department;
        await db.SaveChangesAsync();
        await MeasureAsync(6, false);
        foreach (var job in await db.Jobs.AsNoTracking().ToListAsync())
        {
            var path = $"/api/v1/jobs/{job.Id}";
            Assert.False((await client.GetFromJsonAsync<BackgroundJobDto>(path))!.CanDownloadResult);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"{path}/result")).StatusCode);
        }
        Assert.False(await db.OperationLogs.AnyAsync(a => a.Action == "Jobs.DownloadResult" && a.Outcome == "Success"));
    }

    [PostgresFact]
    public async Task F02B_PreviewLoadsUsersAndRolesInBatches()
    {
        await using var app = new PostgresApp();
        using var client = await app.LoginAsync("sysadmin");
        await using var db = app.CreateDb();
        var from = await db.Departments.SingleAsync(d => d.Code == "DEPT-A");
        var target = await db.Departments.SingleAsync(d => d.Code == "HQ");
        var users = Enumerable.Range(1, 100).Select(i => new ApplicationUser
        {
            Id = Guid.CreateVersion7(), UserName = $"batch{i}", NormalizedUserName = $"BATCH{i}",
            DisplayName = $"批量预览{i}", DepartmentId = from.Id
        }).ToArray();
        db.Users.AddRange(users);
        await db.SaveChangesAsync();
        var ids = users.Select(u => u.Id).ToArray();
        async Task<int> MeasureAsync(int count)
        {
            var before = app.CommandCount;
            var response = await client.PostAsJsonAsync("/api/v1/users/batches/preview",
                new UserBatchInput(ids[..count], "transfer", target.Id, null, null));
            var result = await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<UserBatchPreview>();
            Assert.Equal(count, result!.Rows.Count);
            Assert.All(result.Rows, row => Assert.Null(row.Blocked));
            return app.CommandCount - before;
        }
        await MeasureAsync(1);
        var one = await MeasureAsync(1);
        var hundred = await MeasureAsync(100);
        output.WriteLine($"F02-B preview SQL commands one={one} hundred={hundred}");
        Assert.True(one > 0);
        // The asynchronous automatic audit flush can contribute one concurrent SQL command.
        Assert.InRange(Math.Abs(one - hundred), 0, 1);
        Assert.Equal(100, await db.Users.CountAsync(u => ids.Contains(u.Id) && u.DepartmentId == from.Id));
        Assert.False(await db.UserAssignmentHistory.AnyAsync(h => ids.Contains(h.UserId)));
    }

    [PostgresFact]
    public async Task F02BC_VersionConflict_LastAdmin_Repreview()
    {
        await using var app = new PostgresApp();
        using var client = await app.LoginAsync("sysadmin");
        await using var db = app.CreateDb();
        var ids = await db.Users.Where(u => u.UserName == "emp.a" || u.UserName == "emp.b").OrderBy(u => u.Id).Select(u => u.Id).ToArrayAsync();
        var dept = await db.Departments.SingleAsync(d => d.Code == "HQ");
        async Task<UserBatchPreview> PreviewBatchAsync(Guid[] selected, string action)
        {
            var response = await client.PostAsJsonAsync("/api/v1/users/batches/preview", new { ids = selected, action, departmentId = dept.Id });
            return (await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<UserBatchPreview>())!;
        }
        var first = await PreviewBatchAsync(ids, "transfer");
        var changed = await db.Users.SingleAsync(u => u.Id == ids[1]);
        changed.DisplayName = "changed";
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync($"/api/v1/users/batches/{first.Id}/confirm", null)).StatusCode);
        Assert.False(await db.Users.AnyAsync(u => ids.Contains(u.Id) && u.DepartmentId == dept.Id));
        Assert.False(await db.UserAssignmentHistory.AnyAsync(h => h.BatchId == first.Id));
        var second = await PreviewBatchAsync(ids, "transfer");
        (await client.PostAsync($"/api/v1/users/batches/{second.Id}/confirm", null)).EnsureSuccessStatusCode();
        Assert.Equal(2, await db.UserAssignmentHistory.CountAsync(h => h.BatchId == second.Id));
        var other = await db.Departments.SingleAsync(d => d.Code == "DEPT-A");
        (await client.PostAsJsonAsync("/api/v1/positions", new { code = "X1", name = "异部门岗位", departmentId = other.Id })).EnsureSuccessStatusCode();
        var position = await db.Positions.SingleAsync(p => p.Code == "X1");
        var invalid = await client.PostAsJsonAsync("/api/v1/users/batches/preview",
            new UserBatchInput(ids, "transfer", dept.Id, position.Id, null));
        var wrong = (await invalid.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<UserBatchPreview>())!;
        Assert.All(wrong.Rows, r => Assert.NotNull(r.Blocked));
        Assert.False(await db.Set<UserBatch>().AnyAsync(b => b.Id == wrong.Id));
        foreach (var action in new[] { "disable", "enable" })
        {
            var batch = await PreviewBatchAsync(ids, action);
            (await client.PostAsync($"/api/v1/users/batches/{batch.Id}/confirm", null)).EnsureSuccessStatusCode();
            var active = await db.Users.CountAsync(u => ids.Contains(u.Id) && u.IsActive);
            Assert.Equal(action == "enable" ? 2 : 0, active);
            output.WriteLine($"F02-C batch={batch.Id} action={action} active={active} wrongDepartmentBlocked={wrong.Rows.Count}");
        }
        var admin = await db.Users.SingleAsync(u => u.UserName == "sysadmin");
        var blocked = await PreviewBatchAsync([admin.Id], "disable");
        Assert.NotNull(Assert.Single(blocked.Rows).Blocked);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync($"/api/v1/users/batches/{blocked.Id}/confirm", null)).StatusCode);
        output.WriteLine($"F02-B conflict={first.Id} writes=0 new={second.Id} history=2 lastAdmin={blocked.Rows[0].Blocked}");
    }
}
