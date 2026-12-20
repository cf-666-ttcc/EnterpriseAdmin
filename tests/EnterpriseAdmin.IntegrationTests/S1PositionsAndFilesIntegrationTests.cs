using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Jobs.Dtos;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using EnterpriseAdmin.Api.Modules.Profile.Dtos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EnterpriseAdmin.IntegrationTests;

public sealed class S1PositionsAndFilesIntegrationTests
{
    private static readonly byte[] ValidPngBytes = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+X2dIAAAAASUVORK5CYII=");
    private static readonly string[] HiddenDescriptionColumn = ["description"];

    [PostgresFact]
    public async Task F02A_TransferEmployeeBetweenDepartments_PreservesRolesAndSnapshotNames()
    {
        await using var app = new PostgresApp();
        using var admin = await app.LoginAsync("sysadmin");
        using var empA = await app.LoginAsync("emp.a");

        var tree = await admin.GetFromJsonAsync<DepartmentNodeDto[]>("/api/v1/departments/tree");
        var allDepts = Flatten(tree!).ToList();
        var deptA = allDepts.Single(d => d.Code == "DEPT-A");
        var deptB = allDepts.Single(d => d.Code == "DEPT-B");

        // Create Position A1 in Dept A and Position B1 in Dept B
        var createA1 = await admin.PostAsJsonAsync("/api/v1/positions", new
        {
            code = "DEV-A1",
            name = "研发高级工程师",
            description = "A部门核心研发",
            departmentId = deptA.Id,
            sortOrder = 10
        });
        Assert.Equal(HttpStatusCode.Created, createA1.StatusCode);
        var posA1 = (await createA1.Content.ReadFromJsonAsync<PositionDto>())!;

        var createB1 = await admin.PostAsJsonAsync("/api/v1/positions", new
        {
            code = "MKT-B1",
            name = "市场高级经理",
            description = "B部门市场拓展",
            departmentId = deptB.Id,
            sortOrder = 20
        });
        Assert.Equal(HttpStatusCode.Created, createB1.StatusCode);
        var posB1 = (await createB1.Content.ReadFromJsonAsync<PositionDto>())!;

        var usersPage = await admin.GetFromJsonAsync<PagedResult<UserSummaryDto>>("/api/v1/users?keyword=emp.a");
        var empSummary = usersPage!.Items.Single(u => u.UserName == "emp.a");
        var initialRoles = empSummary.Roles.ToList();

        // Assign emp.a to posA1 inside Dept A
        var assignA1 = await admin.PatchAsJsonAsync($"/api/v1/users/{empSummary.Id}", new
        {
            departmentId = deptA.Id,
            positionId = posA1.Id,
            transferReason = "定岗研发"
        });
        Assert.Equal(HttpStatusCode.OK, assignA1.StatusCode);

        // Personal Center profile now shows real PositionName (F01 <-> F02 linkage)
        var profile = await empA.GetFromJsonAsync<UserProfileDto>("/api/v1/me/profile");
        Assert.Equal("研发高级工程师", profile!.PositionName);

        // Changing department WITHOUT specifying positionId must fail with 400 POSITION_TRANSFER_REQUIRED
        var badTransfer = await admin.PatchAsJsonAsync($"/api/v1/users/{empSummary.Id}", new
        {
            departmentId = deptB.Id
        });
        Assert.Equal(HttpStatusCode.BadRequest, badTransfer.StatusCode);
        var badBody = await badTransfer.Content.ReadAsStringAsync();
        Assert.Contains("POSITION_TRANSFER_REQUIRED", badBody);

        // Transfer emp.a to Dept B + Position B1
        var transfer = await admin.PatchAsJsonAsync($"/api/v1/users/{empSummary.Id}", new
        {
            departmentId = deptB.Id,
            positionId = posB1.Id,
            transferReason = "业务线跨部门调岗"
        });
        Assert.Equal(HttpStatusCode.OK, transfer.StatusCode);
        var updatedEmp = (await transfer.Content.ReadFromJsonAsync<UserSummaryDto>())!;
        Assert.Equal(deptB.Id, updatedEmp.DepartmentId);
        Assert.Equal(posB1.Id, updatedEmp.PositionId);
        Assert.Equal("市场高级经理", updatedEmp.PositionName);
        // Roles MUST NOT be implicitly modified by transfer
        Assert.Equal(initialRoles, updatedEmp.Roles);

        // Rename Dept A and Position A1 to verify history keeps immutable snapshot names
        var renamePos = await admin.PatchAsJsonAsync($"/api/v1/positions/{posA1.Id}", new
        {
            rowVersion = posA1.RowVersion,
            name = "研发架构师（已改名）"
        });
        Assert.Equal(HttpStatusCode.OK, renamePos.StatusCode);

        var renameDept = await admin.PatchAsJsonAsync($"/api/v1/departments/{deptA.Id}", new
        {
            rowVersion = deptA.RowVersion,
            name = "研发中心（已改名）"
        });
        Assert.Equal(HttpStatusCode.OK, renameDept.StatusCode);

        var history = await admin.GetFromJsonAsync<PagedResult<UserAssignmentHistoryDto>>(
            $"/api/v1/users/{empSummary.Id}/assignment-history");
        Assert.NotNull(history);
        Assert.True(history!.Total >= 2);
        var latest = history.Items[0];
        Assert.Equal("研发部（A部门）", latest.FromDepartmentName);
        Assert.Equal("研发高级工程师", latest.FromPositionName);
        Assert.Equal("市场部（B部门）", latest.ToDepartmentName);
        Assert.Equal("市场高级经理", latest.ToPositionName);
        Assert.Equal("业务线跨部门调岗", latest.Reason);
    }

    [PostgresFact]
    public async Task F02C_InUsePositionBlocksDisable_AndConcurrencyVersionReturns409()
    {
        await using var app = new PostgresApp();
        using var admin = await app.LoginAsync("sysadmin");

        var tree = await admin.GetFromJsonAsync<DepartmentNodeDto[]>("/api/v1/departments/tree");
        var deptA = Flatten(tree!).Single(d => d.Code == "DEPT-A");

        var createRes = await admin.PostAsJsonAsync("/api/v1/positions", new
        {
            code = "OPS-LOCK-01",
            name = "运维工程师",
            departmentId = deptA.Id,
            sortOrder = 1
        });
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
        var pos = (await createRes.Content.ReadFromJsonAsync<PositionDto>())!;

        // Assign emp.a to this position
        var users = await admin.GetFromJsonAsync<PagedResult<UserSummaryDto>>("/api/v1/users?keyword=emp.a");
        var empA = users!.Items.Single(u => u.UserName == "emp.a");
        var assign = await admin.PatchAsJsonAsync($"/api/v1/users/{empA.Id}", new
        {
            departmentId = deptA.Id,
            positionId = pos.Id
        });
        Assert.Equal(HttpStatusCode.OK, assign.StatusCode);

        // Attempting to disable an in-use position MUST fail with 409 POSITION_IN_USE
        var disableBlocked = await admin.PatchAsJsonAsync($"/api/v1/positions/{pos.Id}", new
        {
            rowVersion = pos.RowVersion,
            isActive = false
        });
        Assert.Equal(HttpStatusCode.Conflict, disableBlocked.StatusCode);
        Assert.Contains("POSITION_IN_USE", await disableBlocked.Content.ReadAsStringAsync());

        // Valid update advances rowVersion; stale version gets 409 POSITION_VERSION_CONFLICT
        var update1 = await admin.PatchAsJsonAsync($"/api/v1/positions/{pos.Id}", new
        {
            rowVersion = pos.RowVersion,
            description = "新版说明"
        });
        Assert.Equal(HttpStatusCode.OK, update1.StatusCode);
        var posV2 = (await update1.Content.ReadFromJsonAsync<PositionDto>())!;

        var staleUpdate = await admin.PatchAsJsonAsync($"/api/v1/positions/{pos.Id}", new
        {
            rowVersion = pos.RowVersion,
            description = "过时提交"
        });
        Assert.Equal(HttpStatusCode.Conflict, staleUpdate.StatusCode);
        Assert.Contains("POSITION_VERSION_CONFLICT", await staleUpdate.Content.ReadAsStringAsync());

        // Clear emp.a position, then disable succeeds, and disabled position cannot be re-assigned
        var clearPos = await admin.PatchAsJsonAsync($"/api/v1/users/{empA.Id}", new
        {
            departmentId = deptA.Id,
            positionId = (Guid?)null
        });
        Assert.Equal(HttpStatusCode.OK, clearPos.StatusCode);

        var disableOk = await admin.PatchAsJsonAsync($"/api/v1/positions/{pos.Id}", new
        {
            rowVersion = posV2.RowVersion,
            isActive = false
        });
        Assert.Equal(HttpStatusCode.OK, disableOk.StatusCode);

        var reassignDisabled = await admin.PatchAsJsonAsync($"/api/v1/users/{empA.Id}", new
        {
            departmentId = deptA.Id,
            positionId = pos.Id
        });
        Assert.Equal(HttpStatusCode.Conflict, reassignDisabled.StatusCode);
        Assert.Contains("POSITION_INACTIVE", await reassignDisabled.Content.ReadAsStringAsync());
    }

    [PostgresFact]
    public async Task F03AB_FileLifecycle_MultiLinkProtection_DeleteRestoreMissing_AndIdempotentCleanup()
    {
        await using var app = new PostgresApp();
        using var admin = await app.LoginAsync("sysadmin");
        using var empA = await app.LoginAsync("emp.a");

        // Purposes endpoint accessible to authenticated users
        var purposes = await empA.GetFromJsonAsync<FilePurposesResponseDto>("/api/v1/files/purposes");
        Assert.True(purposes!.FileStorageEnabled);
        Assert.Contains(purposes.Purposes, p => p.Purpose == "general");

        // Stats endpoint requires files.manage
        var empStats = await empA.GetAsync("/api/v1/files/stats");
        Assert.Equal(HttpStatusCode.Forbidden, empStats.StatusCode);
        var adminStats = await admin.GetFromJsonAsync<FileStorageStatsDto>("/api/v1/files/stats");
        Assert.NotNull(adminStats);

        // Upload a general PNG file
        var uploaded = await UploadPngAsync(empA, "doc-preview.png", "general");

        // Verify appears in GET /api/v1/files
        var mine = await empA.GetFromJsonAsync<PagedResult<FileListItemDto>>("/api/v1/files?keyword=doc-preview");
        var fileItem = Assert.Single(mine!.Items);
        Assert.Equal("Active", fileItem.Status);
        Assert.True(fileItem.CanPreview);

        // Attach TWO active references to verify F03-B multi-reference protection
        Guid link1Id;
        Guid link2Id;
        string storageKey;
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity = await db.Files.SingleAsync(f => f.Id == uploaded.Id);
            storageKey = entity.StorageKey;
            entity.ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-5);
            var link1 = new FileLink
            {
                Id = Guid.CreateVersion7(),
                FileId = uploaded.Id,
                ResourceType = "DocRefA",
                ResourceId = "ref-1",
                Purpose = "general",
                CreatedById = entity.OwnerId,
                CreatedAtUtc = DateTime.UtcNow
            };
            var link2 = new FileLink
            {
                Id = Guid.CreateVersion7(),
                FileId = uploaded.Id,
                ResourceType = "DocRefB",
                ResourceId = "ref-2",
                Purpose = "general",
                CreatedById = entity.OwnerId,
                CreatedAtUtc = DateTime.UtcNow
            };
            link1Id = link1.Id;
            link2Id = link2.Id;
            db.FileLinks.AddRange(link1, link2);
            await db.SaveChangesAsync();
        }

        // Cannot delete while linked -> 409 FILE_IN_USE
        var delLinked = await empA.DeleteAsync($"/api/v1/files/{uploaded.Id}");
        Assert.Equal(HttpStatusCode.Conflict, delLinked.StatusCode);
        Assert.Contains("FILE_IN_USE", await delLinked.Content.ReadAsStringAsync());

        // Remove 1st link and run cleanup -> still protected by 2nd link!
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var storage = scope.ServiceProvider.GetRequiredService<IFileStorage>();
            await db.FileLinks.Where(l => l.Id == link1Id).ExecuteDeleteAsync();
            var cleaned1 = await MaintenanceJobs.CleanupExpiredFilesAsync(db, storage, DateTime.UtcNow, CancellationToken.None);
            Assert.Equal(0, cleaned1);
            var stillActive = await db.Files.AsNoTracking().SingleAsync(f => f.Id == uploaded.Id);
            Assert.Equal("Active", stillActive.Status);
        }

        // Remove 2nd link -> user soft-deletes -> restores cleanly while physical file exists
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.FileLinks.Where(l => l.Id == link2Id).ExecuteDeleteAsync();
        }

        var delOk = await empA.DeleteAsync($"/api/v1/files/{uploaded.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delOk.StatusCode);

        var restoreOk = await empA.PostAsync($"/api/v1/files/{uploaded.Id}/restore", null);
        Assert.Equal(HttpStatusCode.OK, restoreOk.StatusCode);
        var restored = (await restoreOk.Content.ReadFromJsonAsync<FileListItemDto>())!;
        Assert.Equal("Active", restored.Status);

        // Delete again, remove physical file behind the scenes -> restore detects missing content & marks Missing
        Assert.Equal(HttpStatusCode.NoContent, (await empA.DeleteAsync($"/api/v1/files/{uploaded.Id}")).StatusCode);
        using (var scope = app.Services.CreateScope())
        {
            var storage = scope.ServiceProvider.GetRequiredService<IFileStorage>();
            await storage.DeleteAsync(storageKey, CancellationToken.None);
        }

        var restoreMissing = await empA.PostAsync($"/api/v1/files/{uploaded.Id}/restore", null);
        Assert.Equal(HttpStatusCode.Conflict, restoreMissing.StatusCode);
        Assert.Contains("FILE_CONTENT_MISSING", await restoreMissing.Content.ReadAsStringAsync());

        // Verify PostgreSQL committed Missing status and automatic failure audit + FileLog (not rolled back on 409)
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var missingRow = await db.Files.AsNoTracking().SingleAsync(f => f.Id == uploaded.Id);
            Assert.Equal("Missing", missingRow.Status);
            await PostgresApp.WaitUntilAsync(async () =>
                await db.AuditEvents.AsNoTracking().AnyAsync(a => a.Action == "files.restore" && a.ResourceId == uploaded.Id.ToString() && a.Outcome == "Failure")
                && await db.FileLogs.AsNoTracking().AnyAsync(f => f.FileId == uploaded.Id && f.Action == "Restore" && f.Outcome == "Failed" && f.FailureCode == "FILE_CONTENT_MISSING"));
            var failedAudit = await db.AuditEvents.AsNoTracking()
                .AnyAsync(a => a.Action == "files.restore" && a.ResourceId == uploaded.Id.ToString() && a.Outcome == "Failure");
            Assert.True(failedAudit);
            var failedFileLog = await db.FileLogs.AsNoTracking()
                .AnyAsync(f => f.FileId == uploaded.Id && f.Action == "Restore" && f.Outcome == "Failed" && f.FailureCode == "FILE_CONTENT_MISSING");
            Assert.True(failedFileLog);
        }

        // Upload second unlinked file, expire it, run cleanup twice -> idempotent (1 then 0)
        var tempFile = await UploadPngAsync(empA, "temp-cleanup.png", "general");
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var storage = scope.ServiceProvider.GetRequiredService<IFileStorage>();
            var entity = await db.Files.SingleAsync(f => f.Id == tempFile.Id);
            entity.ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-10);
            await db.SaveChangesAsync();

            var firstRun = await MaintenanceJobs.CleanupExpiredFilesAsync(db, storage, DateTime.UtcNow, CancellationToken.None);
            var secondRun = await MaintenanceJobs.CleanupExpiredFilesAsync(db, storage, DateTime.UtcNow, CancellationToken.None);
            Assert.Equal(1, firstRun);
            Assert.Equal(0, secondRun);
            var expiredRow = await db.Files.AsNoTracking().SingleAsync(f => f.Id == tempFile.Id);
            Assert.Equal("Expired", expiredRow.Status);
        }
    }

    [PostgresFact]
    public async Task F05C_TablePreferencesGroup_IsolatesPerTableKeyAndValidatesSchema()
    {
        await using var app = new PostgresApp();
        using var empA = await app.LoginAsync("emp.a");

        var prefs0 = await empA.GetFromJsonAsync<UserPreferencesDto>("/api/v1/me/preferences");
        Assert.NotNull(prefs0!.Tables);

        var patch1 = await empA.PatchAsJsonAsync("/api/v1/me/preferences/tables", new
        {
            rowVersion = prefs0.Tables.RowVersion,
            values = new Dictionary<string, object?>
            {
                ["organization.positions"] = new { density = "small", hiddenColumns = HiddenDescriptionColumn }
            }
        });
        Assert.Equal(HttpStatusCode.OK, patch1.StatusCode);

        var reloaded = await empA.GetFromJsonAsync<UserPreferencesDto>("/api/v1/me/preferences");
        Assert.True(reloaded!.Tables.Effective.ContainsKey("organization.positions"));
        Assert.False(reloaded.Tables.Effective.ContainsKey("organization.users"));
        Assert.Equal("small", reloaded.Tables.Effective["organization.positions"].GetProperty("density").GetString());

        // Invalid schema values in tables group must return 400 VALIDATION_ERROR
        var badDensity = await empA.PatchAsJsonAsync("/api/v1/me/preferences/tables", new
        {
            rowVersion = reloaded.Tables.RowVersion,
            values = new Dictionary<string, object?>
            {
                ["organization.positions"] = new { density = "huge" }
            }
        });
        Assert.Equal(HttpStatusCode.BadRequest, badDensity.StatusCode);
        Assert.Contains("VALIDATION_ERROR", await badDensity.Content.ReadAsStringAsync());

        // Non-IANA Windows timezone ID must be rejected
        var badTz = await empA.PatchAsJsonAsync("/api/v1/me/preferences/locale", new
        {
            rowVersion = reloaded.Locale.RowVersion,
            values = new Dictionary<string, object?>
            {
                ["timezone"] = "China Standard Time"
            }
        });
        Assert.Equal(HttpStatusCode.BadRequest, badTz.StatusCode);
    }

    [PostgresFact]
    public async Task F02_DepartmentDisableBlockedByActivePosition_AndDescriptionMaxLengthValidated()
    {
        await using var app = new PostgresApp();
        using var admin = await app.LoginAsync("sysadmin");

        // Create a dedicated empty department + active position under it
        var deptRes = await admin.PostAsJsonAsync("/api/v1/departments", new
        {
            name = "临时测试部",
            code = "TEMP-DEPT-POS",
            sortOrder = 99
        });
        Assert.Equal(HttpStatusCode.Created, deptRes.StatusCode);
        var dept = (await deptRes.Content.ReadFromJsonAsync<DepartmentNodeDto>())!;

        var posRes = await admin.PostAsJsonAsync("/api/v1/positions", new
        {
            code = "TEMP-POS-01",
            name = "临时测试岗",
            departmentId = dept.Id,
            sortOrder = 1
        });
        Assert.Equal(HttpStatusCode.Created, posRes.StatusCode);
        var pos = (await posRes.Content.ReadFromJsonAsync<PositionDto>())!;

        // Disabling department with active position (even with 0 users) must return 409 DEPARTMENT_HAS_ACTIVE_POSITIONS
        var disableDept = await admin.PatchAsJsonAsync($"/api/v1/departments/{dept.Id}", new
        {
            isActive = false,
            rowVersion = dept.RowVersion
        });
        Assert.Equal(HttpStatusCode.Conflict, disableDept.StatusCode);
        Assert.Contains("DEPARTMENT_HAS_ACTIVE_POSITIONS", await disableDept.Content.ReadAsStringAsync());

        // Updating position description > 300 chars must return 400 VALIDATION_ERROR (not 500)
        var longDesc = await admin.PatchAsJsonAsync($"/api/v1/positions/{pos.Id}", new
        {
            description = new string('x', 301),
            rowVersion = pos.RowVersion
        });
        Assert.Equal(HttpStatusCode.BadRequest, longDesc.StatusCode);
        Assert.Contains("VALIDATION_ERROR", await longDesc.Content.ReadAsStringAsync());
    }

    [PostgresFact]
    public async Task F03_ExactLimitUpload_DateFilterNormalization_AndCrossUserIsolation()
    {
        await using var app = new PostgresApp();
        using var empA = await app.LoginAsync("emp.a");
        using var admin = await app.LoginAsync("sysadmin");

        // 1. Unspecified DateTimeKind query params must not cause Npgsql 500; invalid range returns 400
        var dateListRes = await empA.GetAsync("/api/v1/files?fromUtc=2026-12-01&toUtc=2026-12-31");
        Assert.Equal(HttpStatusCode.OK, dateListRes.StatusCode);
        var invalidRangeRes = await empA.GetAsync("/api/v1/files?fromUtc=2026-12-31T00:00:00Z&toUtc=2026-12-01T00:00:00Z");
        Assert.Equal(HttpStatusCode.BadRequest, invalidRangeRes.StatusCode);
        Assert.Contains("INVALID_DATE_RANGE", await invalidRangeRes.Content.ReadAsStringAsync());

        // 2. Filename > 256 chars returns 400 FILE_NAME_TOO_LONG (not 500)
        using (var longNameForm = new MultipartFormDataContent())
        {
            var c = new ByteArrayContent(ValidPngBytes);
            c.Headers.ContentType = MediaTypeHeaderValue.Parse("image/png");
            longNameForm.Add(c, "file", new string('a', 260) + ".png");
            var longNameRes = await empA.PostAsync("/api/v1/files?purpose=general", longNameForm);
            Assert.Equal(HttpStatusCode.BadRequest, longNameRes.StatusCode);
            Assert.Contains("FILE_NAME_TOO_LONG", await longNameRes.Content.ReadAsStringAsync());
        }

        // 3. Exact 10 MB general upload succeeds (multipart overhead allowed), 10 MB + 1 byte returns 413 FILE_TOO_LARGE
        var exactMaxBytes = new byte[LocalFileStorage.MaxUploadBytes];
        Array.Fill(exactMaxBytes, (byte)'a');
        using (var exactForm = new MultipartFormDataContent())
        {
            var c = new ByteArrayContent(exactMaxBytes);
            c.Headers.ContentType = MediaTypeHeaderValue.Parse("text/plain");
            exactForm.Add(c, "file", "exact-10mb.txt");
            var exactRes = await empA.PostAsync("/api/v1/files?purpose=general", exactForm);
            Assert.Equal(HttpStatusCode.Created, exactRes.StatusCode);
        }

        var overMaxBytes = new byte[LocalFileStorage.MaxUploadBytes + 1];
        Array.Fill(overMaxBytes, (byte)'a');
        using (var overForm = new MultipartFormDataContent())
        {
            var c = new ByteArrayContent(overMaxBytes);
            c.Headers.ContentType = MediaTypeHeaderValue.Parse("text/plain");
            overForm.Add(c, "file", "over-10mb.txt");
            var overRes = await empA.PostAsync("/api/v1/files?purpose=general", overForm);
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, overRes.StatusCode);
            Assert.Contains("FILE_TOO_LARGE", await overRes.Content.ReadAsStringAsync());
        }

        // Far-over-limit upload (> MaxUploadFileBytes + multipart headroom) must ALSO return 413 FILE_TOO_LARGE, not 400
        var wayOverBytes = new byte[LocalFileStorage.MaxUploadBytes + 512 * 1024];
        Array.Fill(wayOverBytes, (byte)'a');
        using (var wayOverForm = new MultipartFormDataContent())
        {
            var c = new ByteArrayContent(wayOverBytes);
            c.Headers.ContentType = MediaTypeHeaderValue.Parse("text/plain");
            wayOverForm.Add(c, "file", "way-over-10.5mb.txt");
            var wayOverRes = await empA.PostAsync("/api/v1/files?purpose=general", wayOverForm);
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, wayOverRes.StatusCode);
            Assert.Contains("FILE_TOO_LARGE", await wayOverRes.Content.ReadAsStringAsync());
        }

        // 4. Cross-user isolation: admin cannot preview/download/delete emp.a's general file,
        //    and low-privilege emp.a cannot preview sysadmin's active avatar without users.read scope
        var empGeneral = await UploadPngAsync(empA, "private-emp.png", "general");
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/v1/files/{empGeneral.Id}/preview")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/v1/files/{empGeneral.Id}/download")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync($"/api/v1/files/{empGeneral.Id}")).StatusCode);

        var adminProfile = (await admin.GetFromJsonAsync<UserProfileDto>("/api/v1/me/profile"))!;
        var adminAvatar = await UploadPngAsync(admin, "admin-avatar.png", "avatar");
        var bindAvatarRes = await admin.PutAsJsonAsync("/api/v1/me/avatar", new
        {
            fileId = adminAvatar.Id,
            rowVersion = adminProfile.AvatarRowVersion
        });
        Assert.Equal(HttpStatusCode.OK, bindAvatarRes.StatusCode);

        // emp.a lacks users.read -> cannot preview sysadmin's avatar (404)
        Assert.Equal(HttpStatusCode.NotFound, (await empA.GetAsync($"/api/v1/files/{adminAvatar.Id}/preview")).StatusCode);

        // Bind emp.a avatar -> sysadmin (has company-wide users.read) CAN preview emp.a's avatar (200)
        var empProfile = (await empA.GetFromJsonAsync<UserProfileDto>("/api/v1/me/profile"))!;
        var empAvatar = await UploadPngAsync(empA, "emp-avatar.png", "avatar");
        var bindEmpRes = await empA.PutAsJsonAsync("/api/v1/me/avatar", new
        {
            fileId = empAvatar.Id,
            rowVersion = empProfile.AvatarRowVersion
        });
        Assert.Equal(HttpStatusCode.OK, bindEmpRes.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/v1/files/{empAvatar.Id}/preview")).StatusCode);
    }

    private static IEnumerable<DepartmentNodeDto> Flatten(IEnumerable<DepartmentNodeDto> nodes)
    {
        foreach (var node in nodes)
        {
            yield return node;
            foreach (var child in Flatten(node.Children))
            {
                yield return child;
            }
        }
    }

    private static async Task<StoredFileDto> UploadPngAsync(HttpClient client, string fileName, string purpose)
    {
        using var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(ValidPngBytes);
        content.Headers.ContentType = MediaTypeHeaderValue.Parse("image/png");
        form.Add(content, "file", fileName);
        using var res = await client.PostAsync($"/api/v1/files?purpose={purpose}", form);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<StoredFileDto>())!;
    }
}
