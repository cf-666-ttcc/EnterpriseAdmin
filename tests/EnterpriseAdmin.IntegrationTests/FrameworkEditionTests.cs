using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules;
using EnterpriseAdmin.Api.Modules.Jobs.Configuration;
using EnterpriseAdmin.Api.Modules.Jobs.Controllers;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.IntegrationTests;

public sealed class FrameworkEditionTests
{
    private static readonly string[] OpsOperatorRoles = ["OpsOperator"];
    [PostgresFact]
    public async Task FreshEmptyDatabase_BootstrapAndMenuInit_SupportsCoreManagementWithoutDevSeed()
    {
        await using var app = PostgresApp.CreateUnseeded();
        await using (var db = app.CreateDb())
        {
            var tables = await db.Database.SqlQueryRaw<string>("""
                SELECT table_name AS "Value"
                FROM information_schema.tables
                WHERE table_schema = current_schema() AND table_type = 'BASE TABLE'
                """).ToListAsync();

            Assert.Contains("users", tables);
            Assert.Contains("departments", tables);
            Assert.Contains("menus", tables);
            Assert.Contains("user_preferences", tables);
            Assert.Contains("file_links", tables);

#if !INCLUDE_EXAMPLE_MODULES
            Assert.Equal("framework", ModuleCatalog.Edition);
            Assert.DoesNotContain("expense_requests", tables);
            Assert.DoesNotContain("expense_actions", tables);
            Assert.DoesNotContain("assets", tables);
#endif
        }

        // 1. Bootstrap production admin without --seed
        var adminPassword = $"ProdAdmin!{Guid.NewGuid():N}";
        var bootstrapConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["BOOTSTRAP_ADMIN_USERNAME"] = "bootadmin",
                ["BOOTSTRAP_ADMIN_PASSWORD"] = adminPassword,
                ["BOOTSTRAP_ADMIN_EMAIL"] = "bootadmin@example.local",
                ["BOOTSTRAP_ADMIN_DISPLAY_NAME"] = "初始化管理员",
            })
            .Build();

        var bootstrap = await ProductionAdminBootstrap.RunFromConfigurationAsync(
            app.Services, bootstrapConfig, NullLogger.Instance);
        Assert.True(bootstrap.Succeeded, bootstrap.ErrorMessage);

        // 2. Preview, apply, and verify idempotent re-run of --init-menus
        var preview = await ProductionMenuInitializer.RunAsync(app.Services, NullLogger.Instance, preview: true);
        Assert.False(preview.HasConflicts);
        Assert.True(preview.MenusCreated > 0);
        Assert.True(preview.RoleMenusCreated > 0);

        var applied = await ProductionMenuInitializer.RunAsync(app.Services, NullLogger.Instance, preview: false);
        Assert.False(applied.HasConflicts);
        Assert.Equal(preview.MenusCreated, applied.MenusCreated);
        Assert.Equal(preview.RoleMenusCreated, applied.RoleMenusCreated);

        var rerun = await ProductionMenuInitializer.RunAsync(app.Services, NullLogger.Instance, preview: false);
        Assert.Equal(0, rerun.MenusCreated);
        Assert.Equal(0, rerun.RoleMenusCreated);

        using (var scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IAuthCacheInvalidator>().InvalidateAsync();
        }

        // 3. Login and verify core org/role/menu operations work without example modules
        using var admin = await app.LoginAsync("bootadmin", adminPassword);

        var me = await admin.GetFromJsonAsync<JsonElement>("/api/v1/auth/me");
        var routes = me.GetProperty("accessibleRoutes").EnumerateArray()
            .Select(r => r.GetProperty("path").GetString())
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains("/", routes);
        Assert.Contains("/profile", routes);
        Assert.Contains("/organization/departments", routes);
        Assert.Contains("/organization/users", routes);
        Assert.Contains("/permissions/roles", routes);
        Assert.Contains("/permissions/menus", routes);

#if !INCLUDE_EXAMPLE_MODULES
        Assert.DoesNotContain("/expenses", routes);
        Assert.DoesNotContain("/assets", routes);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/v1/expenses")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/v1/assets")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/v1/dashboard/summary")).StatusCode);
#endif

        var deptRes = await admin.PostAsJsonAsync("/api/v1/departments", new
        {
            code = "OPS-01",
            name = "平台运维部",
            sortOrder = 10
        });
        Assert.Equal(HttpStatusCode.Created, deptRes.StatusCode);
        var deptId = (await deptRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var roleRes = await admin.PostAsJsonAsync("/api/v1/roles", new
        {
            name = "OpsOperator",
            description = "平台操作员"
        });
        Assert.Equal(HttpStatusCode.Created, roleRes.StatusCode);

        var userRes = await admin.PostAsJsonAsync("/api/v1/users", new
        {
            userName = "ops.user",
            displayName = "运维人员",
            email = "ops.user@example.local",
            departmentId = deptId,
            initialPassword = "OpsUser!2026",
            roles = OpsOperatorRoles
        });
        Assert.Equal(HttpStatusCode.Created, userRes.StatusCode);

        var menusRes = await admin.GetAsync("/api/v1/menus/tree");
        Assert.Equal(HttpStatusCode.OK, menusRes.StatusCode);
    }

    [PostgresFact]
    public async Task Retention_PreservesUnregisteredJobsWithAndWithoutBatchKeys()
    {
        await using var app = new PostgresApp();
        await using var db = app.CreateDb();
        var owner = await db.Users.Select(u => u.Id).FirstAsync();
        var now = DateTime.UtcNow;
        var jobs = new string?[] { null, "archived-batch" }.Select(key => new BackgroundJob
        {
            Id = Guid.NewGuid(), OwnerId = owner, JobType = "RemovedModuleExport",
            Status = BackgroundJobStatus.Succeeded, Progress = 100, Attempts = 1, DeduplicationKey = key,
            CreatedAtUtc = now.AddDays(-61), UpdatedAtUtc = now.AddDays(-60)
        }).ToArray();
        db.Jobs.AddRange(jobs);
        await db.SaveChangesAsync();
        var retention = app.Services.GetRequiredService<IOptions<RetentionOptions>>().Value;
        await JobWorkerService.ApplyRetentionAsync(db, retention, now, default);
        await JobWorkerService.ApplyRetentionAsync(db, retention, now, default);
        Assert.Equal(jobs.Select(j => j.Id).Order(), await db.Jobs.Select(j => j.Id).OrderBy(id => id).ToListAsync());
        Assert.Empty(await db.JobReceipts.ToListAsync());
    }

    [PostgresFact]
    public async Task UnavailableResources_AreExcludedFromNavigationAndPreservedOnRoleSave()
    {
        await using var app = new PostgresApp();
        await using var db = app.CreateDb();
        var role = await db.Roles.SingleAsync(r => r.Name == "Employee");
        var grant = new RolePermissionGrant { Id = Guid.NewGuid(), RoleId = role.Id, PermissionCode = "removed.read" };
        var removed = new MenuItem
        {
            Id = Guid.NewGuid(), Code = "menu.removed", Title = "旧模块", Path = "/removed",
            PermissionCode = grant.PermissionCode, ComponentKey = "RemovedPage"
        };
        var binding = new RoleMenu { Id = Guid.NewGuid(), MenuItem = removed, RoleId = role.Id };
        db.AddRange(grant, binding,
            new MenuItem { Code = "menu.public_removed", Title = "旧页面", Path = "/gone", ComponentKey = "GonePage", IsPublic = true },
            new MenuItem { Code = "menu.portal", Title = "自定义门户", Path = "/portal", IsPublic = true });
        await db.SaveChangesAsync();

        using var employee = await app.LoginAsync("emp.a");
        var me = await employee.GetFromJsonAsync<JsonElement>("/api/v1/auth/me");
        var paths = me.GetProperty("accessibleRoutes").EnumerateArray().Select(r => r.GetProperty("path").GetString()).ToList();
        Assert.Contains("/portal", paths);
        Assert.DoesNotContain("/removed", paths);
        Assert.DoesNotContain("/gone", paths);
        Assert.DoesNotContain(me.GetProperty("permissions").EnumerateArray(), p => p.GetString() == grant.PermissionCode);

        using var admin = await app.LoginAsync("sysadmin");
        var edit = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/roles/{role.Id}");
        var response = await admin.PutAsJsonAsync($"/api/v1/roles/{role.Id}/grants", new
        {
            rowVersion = edit.GetProperty("rowVersion"),
            grants = edit.GetProperty("grants"),
            menuIds = edit.GetProperty("menuIds").EnumerateArray().Select(x => x.GetGuid()).Where(id => id != removed.Id)
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(await db.RolePermissionGrants.AnyAsync(g => g.Id == grant.Id));
        Assert.True(await db.RoleMenus.AnyAsync(b => b.Id == binding.Id));
    }

    [PostgresFact]
    public async Task UnknownJobs_AreNotExecutedAndCustomBindingsSurviveMenuInitialization()
    {
        await using var app = new PostgresApp();
        await using (var db = app.CreateDb())
        {
            var utcNow = DateTime.UtcNow;
            var owner = await db.Users.SingleAsync(u => u.UserName == "emp.a");

            // Simulate custom menu, custom role binding, and legacy historical job records from a previous edition
            var customRole = new ApplicationRole
            {
                Id = Guid.NewGuid(),
                Name = "LegacyRegionalRole",
                NormalizedName = "LEGACYREGIONALROLE",
                Description = "Existing custom role",
                CreatedAtUtc = utcNow,
                UpdatedAtUtc = utcNow
            };
            var customMenu = new MenuItem
            {
                Id = Guid.NewGuid(),
                Type = MenuType.Menu,
                Code = "menu.custom_legacy_portal",
                Title = "旧版自定义门户",
                Path = "/legacy/portal",
                IsVisible = true,
                IsActive = true,
                SortOrder = 95,
                RowVersion = Guid.NewGuid(),
                CreatedAtUtc = utcNow,
                UpdatedAtUtc = utcNow
            };
            db.Roles.Add(customRole);
            db.MenuItems.Add(customMenu);
            await db.SaveChangesAsync();

            db.RoleMenus.Add(new RoleMenu
            {
                Id = Guid.NewGuid(),
                RoleId = customRole.Id,
                MenuItemId = customMenu.Id
            });

            var legacyPendingJob = new BackgroundJob
            {
                Id = Guid.NewGuid(),
                OwnerId = owner.Id,
                JobType = "LegacyRemovedModuleJob",
                Status = BackgroundJobStatus.Pending,
                CreatedAtUtc = utcNow.AddMinutes(-5),
                UpdatedAtUtc = utcNow.AddMinutes(-5)
            };
            var legacySucceededJob = new BackgroundJob
            {
                Id = Guid.NewGuid(),
                OwnerId = owner.Id,
                JobType = "LegacyRemovedModuleJob",
                Status = BackgroundJobStatus.Succeeded,
                Progress = 100,
                Attempts = 1,
                ResultFileId = Guid.NewGuid(),
                CreatedAtUtc = utcNow.AddMinutes(-10),
                UpdatedAtUtc = utcNow.AddMinutes(-9)
            };
            db.Jobs.AddRange(legacyPendingJob, legacySucceededJob);
            await db.SaveChangesAsync();

            // Re-running menu initializer preserves custom menu & custom role binding
            var rerun = await ProductionMenuInitializer.EnsureMenusAndBuiltInRoleBindingsAsync(db, utcNow);
            Assert.False(rerun.HasConflicts);
            Assert.True(await db.MenuItems.AnyAsync(m => m.Code == "menu.custom_legacy_portal"));
            Assert.Single(await db.RoleMenus.Where(rm => rm.RoleId == customRole.Id).ToListAsync());

            // Processing pending legacy unknown-type job: NOT deleted, NOT mis-executed, clearly marked terminal
            var processor = app.Services.GetRequiredService<JobProcessor>();
            Assert.True(await processor.ProcessNextJobAsync(default));

            var reloadedPending = await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == legacyPendingJob.Id);
            Assert.Equal(BackgroundJobStatus.Failed, reloadedPending.Status);
            Assert.Contains("LegacyRemovedModuleJob", reloadedPending.ErrorMessage);
            Assert.Contains("所属模块未装入", reloadedPending.ErrorMessage);

            // Legacy succeeded job remains intact
            var reloadedSucceeded = await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == legacySucceededJob.Id);
            Assert.Equal(BackgroundJobStatus.Succeeded, reloadedSucceeded.Status);

            using var empClient = await app.LoginAsync("emp.a");
            var list = await empClient.GetFromJsonAsync<PagedResult<BackgroundJobDto>>("/api/v1/jobs?page=1&pageSize=20");
            var failedDto = list!.Items.Single(j => j.Id == legacyPendingJob.Id);
            var succeededDto = list.Items.Single(j => j.Id == legacySucceededJob.Id);
            Assert.False(failedDto.CanRetry);
            Assert.False(failedDto.CanDownloadResult);
            Assert.False(succeededDto.CanDownloadResult);

            Assert.Equal(HttpStatusCode.Conflict, (await empClient.PostAsync($"/api/v1/jobs/{legacyPendingJob.Id}/retry", null)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await empClient.GetAsync($"/api/v1/jobs/{legacySucceededJob.Id}/result")).StatusCode);
        }
    }
}
