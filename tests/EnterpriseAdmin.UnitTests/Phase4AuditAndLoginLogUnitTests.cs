using System.Net;
using System.Security.Claims;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit;
using EnterpriseAdmin.Api.Modules.Audit.Contracts;
using EnterpriseAdmin.Api.Modules.Audit.Application;
using EnterpriseAdmin.Api.Modules.Audit.Controllers;
using EnterpriseAdmin.Api.Modules.Audit.Entities;
using EnterpriseAdmin.Api.Modules.Audit.Persistence;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Audit.Dtos;
using EnterpriseAdmin.Api.Modules.Jobs.Configuration;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using AppJob = EnterpriseAdmin.Api.Modules.Jobs.Entities.BackgroundJob;

namespace EnterpriseAdmin.UnitTests;

public sealed class Phase4AuditAndLoginLogUnitTests
{
    private sealed class FakeTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class TogglePermissionAuthScope(Guid userId, bool allowAuditRead) : IAuthorizationScopeService
    {
        public bool AllowAuditRead { get; set; } = allowAuditRead;

        private readonly UserAuthContext _ctx = new(userId, "auditor", "审计专员", null, null, ["Auditor"], [], []);

        public Task<UserAuthContext> GetCurrentUserContextAsync(Guid id, CancellationToken ct) =>
            Task.FromResult(_ctx);

        public Task<EffectiveDataScope> RequirePermissionAndScopeAsync(PermissionScopeQuery query, CancellationToken ct)
        {
            if (query.PermissionCode == AuditModule.Read && !AllowAuditRead)
            {
                throw ApiException.Forbidden("PERMISSION_DENIED", "缺少审计查看权限");
            }
            return Task.FromResult(new EffectiveDataScope(true, true, true, new HashSet<Guid>()));
        }

        public async Task<(UserAuthContext Context, EffectiveDataScope Scope)> RequirePermissionWithContextAsync(
            PermissionScopeQuery query, CancellationToken ct)
        {
            var scope = await RequirePermissionAndScopeAsync(query, ct);
            return (_ctx, scope);
        }

        public Task<UserAuthContext> RequireAnyPermissionWithContextAsync(AnyPermissionQuery query, CancellationToken ct) =>
            Task.FromResult(_ctx);

        public Task EnsureCanDelegateRolesAsync(UserAuthContext actor, IReadOnlyCollection<string> targetRoleNames, CancellationToken ct) =>
            Task.CompletedTask;

        public IQueryable<T> ApplyUserScope<T>(
            IQueryable<T> query,
            Guid currentUserId,
            EffectiveDataScope scope,
            System.Linq.Expressions.Expression<Func<T, Guid>> userIdSelector,
            System.Linq.Expressions.Expression<Func<T, Guid?>> departmentIdSelector) => query;

        public Task<IReadOnlyList<Guid>> FindAuthorizedUsersAsync(AuthorizedUsersQuery query, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<Guid>>([]);
    }

    private static AppDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"Phase4_{Guid.NewGuid():N}")
            .Options);

    [Fact]
    public async Task AuditWriter_RecordsNormalizedClientIp_AndQuerySupports6DimensionalFiltering()
    {
        var now = new DateTimeOffset(2026, 12, 18, 15, 0, 0, TimeSpan.Zero);
        var clock = new FakeTimeProvider(now);
        await using var db = CreateDb();

        var httpContext = new DefaultHttpContext();
        httpContext.Connection.RemoteIpAddress = IPAddress.Parse("::ffff:192.168.10.25");
        var accessor = new HttpContextAccessor { HttpContext = httpContext };

        var actor1 = Guid.CreateVersion7();
        var actor2 = Guid.CreateVersion7();
        var writer = new AuditWriter(db, timeProvider: clock, httpContextAccessor: accessor);
        writer.Stage(new AuditEventCommand(actor1, "张三", "users.reset_password", "User", "u-100", "Success", "trace-match"));
        writer.Stage(new AuditEventCommand(actor2, "李四", "roles.delete", "Role", "r-200", "Denied", "trace-other"));
        await db.SaveChangesAsync();

        var stored = await db.AuditEvents.OrderBy(a => a.Action).ToListAsync();
        Assert.All(stored, e => Assert.Equal("192.168.10.25", e.ClientIp));

        var auth = new TogglePermissionAuthScope(actor1, allowAuditRead: true);
        var queries = new AuditEventQueries(new EfAuditEventReader(db), auth, clock);
        var controller = new AuditEventsController(queries, auth, new AuditTraceService(db, []))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, actor1.ToString())], "Test"))
                }
            }
        };

        var result = await controller.List(new AuditEventListFilters(
            Page: 1,
            PageSize: 20,
            Action: "reset_password",
            TraceId: "trace-match",
            FromUtc: now.UtcDateTime.AddDays(-1),
            ToUtc: now.UtcDateTime.AddDays(1),
            ActorId: actor1,
            ActorName: "张",
            ResourceType: "User",
            ResourceId: "u-100",
            Outcome: "Success",
            ClientIp: "192.168.10"), CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var paged = Assert.IsType<EnterpriseAdmin.Api.Common.Models.PagedResult<AuditEventDto>>(ok.Value);
        var item = Assert.Single(paged.Items);
        Assert.Equal("192.168.10.25", item.ClientIp);
        Assert.Equal("users.reset_password", item.Action);

        // > 90 day range rejected
        var rangeErr = await Assert.ThrowsAsync<ApiException>(() => queries.ListAsync(
            new AuditEventListQuery(new AuditEventListFilters(
                Page: 1, PageSize: 20, FromUtc: now.UtcDateTime.AddDays(-91), ToUtc: now.UtcDateTime), actor1),
            CancellationToken.None));
        Assert.Equal("AUDIT_RANGE_TOO_LARGE", rangeErr.Code);

        // Invalid outcome rejected
        var outcomeErr = await Assert.ThrowsAsync<ApiException>(() => queries.ListAsync(
            new AuditEventListQuery(new AuditEventListFilters(Outcome: "Bogus"), actor1), CancellationToken.None));
        Assert.Equal("AUDIT_INVALID_OUTCOME", outcomeErr.Code);
    }

    [Fact]
    public async Task AuditExportJob_GeneratesSanitizedCsv_AndRechecksPermissionsOnExecuteAndDownload()
    {
        var now = new DateTimeOffset(2026, 12, 18, 15, 0, 0, TimeSpan.Zero);
        var clock = new FakeTimeProvider(now);
        await using var db = CreateDb();
        var ownerId = Guid.CreateVersion7();

        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.CreateVersion7(),
            ActorId = ownerId,
            ActorName = "=HYPERLINK(\"http://evil\")",
            Action = "users.update",
            ResourceType = "User",
            ResourceId = "u-1",
            Outcome = "Success",
            ClientIp = "10.0.0.5",
            TraceId = "trace-csv",
            MetadataJson = "{\"reason\":\"+1+2\"}",
            CreatedAtUtc = now.UtcDateTime.AddMinutes(-5)
        });
        await db.SaveChangesAsync();

        var auth = new TogglePermissionAuthScope(ownerId, allowAuditRead: true);
        var queries = new AuditEventQueries(new EfAuditEventReader(db), auth, clock);
        var exportJob = new AuditExportJob(
            runner: null!,
            dispatcher: null!,
            authScope: auth,
            queries: queries,
            options: Options.Create(new ExportsOptions { MaxRows = 100 }),
            timeProvider: clock);

        var job = new AppJob
        {
            Id = Guid.CreateVersion7(),
            JobType = AuditExportJob.JobType,
            OwnerId = ownerId,
            CorrelationId = "corr-1",
            CreatedAtUtc = now.UtcDateTime,
            UpdatedAtUtc = now.UtcDateTime
        };

        var file = await exportJob.ExecuteAsync(job, CancellationToken.None);
        Assert.NotNull(file);
        await using (file.Content)
        {
            using var reader = new StreamReader(file.Content, leaveOpen: true);
            var csv = await reader.ReadToEndAsync();
            // Formula injection neutralization prefixes leading '=' with single quote
            Assert.Contains("'=HYPERLINK", csv);
            Assert.Contains("10.0.0.5", csv);
        }

        // Revoking audit.read blocks both download and execution
        auth.AllowAuditRead = false;
        var dlErr = await Assert.ThrowsAsync<ApiException>(() =>
            exportJob.EvaluateDownloadsAsync(ownerId, AuditExportJob.JobType,
                [new JobResultRequest(job.Id, job.PayloadJson)], CancellationToken.None));
        Assert.Equal("EXPORT_PERMISSION_REVOKED", dlErr.Code);

        await Assert.ThrowsAsync<PermanentJobException>(() => exportJob.ExecuteAsync(job, CancellationToken.None));
    }

    [Fact]
    public async Task LoginLogWriterAndController_RecordEventsAndReturn24hSummary()
    {
        var now = new DateTimeOffset(2026, 12, 18, 15, 0, 0, TimeSpan.Zero);
        var clock = new FakeTimeProvider(now);
        await using var db = CreateDb();
        var userId = Guid.CreateVersion7();

        var writer = new LoginLogWriter(db, timeProvider: clock);
        await writer.WriteAsync(new LoginLogWriteCommand(
            userId, "alice", "Alice", LoginEventTypes.LoginSuccess, null, "10.1.1.1",
            "Mozilla/5.0 (Windows NT 10.0) Chrome/132.0.0.0", Guid.CreateVersion7(), "tr-1"));
        await writer.WriteAsync(new LoginLogWriteCommand(
            userId, "alice", "Alice", LoginEventTypes.LoginFailure, "INVALID_CREDENTIALS", "10.1.1.9",
            "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) Firefox/131.0", null, "tr-2"));
        await writer.WriteAsync(new LoginLogWriteCommand(
            userId, "alice", "Alice", LoginEventTypes.AccountLocked, "ACCOUNT_LOCKED", "10.1.1.9",
            "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) Firefox/131.0", null, "tr-3"));

        var auth = new TogglePermissionAuthScope(userId, allowAuditRead: true);
        var queries = new LoginLogQueries(new EfLoginLogReader(db), auth, clock);
        var controller = new LoginLogsController(queries)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId.ToString())], "Test"))
                }
            }
        };

        var summaryResult = await controller.GetSummary(CancellationToken.None);
        var summaryOk = Assert.IsType<OkObjectResult>(summaryResult.Result);
        var summary = Assert.IsType<EnterpriseAdmin.Api.Modules.Audit.Dtos.LoginLogSummaryDto>(summaryOk.Value);
        Assert.Equal(1, summary.SuccessCount);
        Assert.Equal(1, summary.FailureCount);
        Assert.Equal(1, summary.LockedCount);
        Assert.Equal(1, summary.UniqueFailedIpCount);
        Assert.Equal("10.1.1.9", Assert.Single(summary.TopFailedIps).Key);
        Assert.Equal(2, Assert.Single(summary.TopFailedIps).Count);

        var mineResult = await controller.ListMine(new LoginLogPageFilters(1, 20), CancellationToken.None);
        var mineOk = Assert.IsType<OkObjectResult>(mineResult.Result);
        var mine = Assert.IsType<EnterpriseAdmin.Api.Common.Models.PagedResult<EnterpriseAdmin.Api.Modules.Audit.Dtos.LoginLogDto>>(mineOk.Value);
        Assert.Equal(3, mine.Total);
        Assert.Contains(mine.Items, x => x.Browser == "Chrome 132" && x.OperatingSystem == "Windows");
    }
}
