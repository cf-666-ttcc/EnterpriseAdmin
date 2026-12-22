using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Modules.Logging.Api;
using EnterpriseAdmin.Api.Modules.Logging.Collectors;
using EnterpriseAdmin.Api.Modules.Logging.Contracts;
using EnterpriseAdmin.Api.Modules.Logging.Domain;
using EnterpriseAdmin.Api.Modules.Logging.Infrastructure.Partitioning;
using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using EnterpriseAdmin.Api.Modules.Permissions.Dtos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EnterpriseAdmin.IntegrationTests;

public sealed class LoggingIntegrationTests
{
    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    [PostgresFact]
    public async Task AllTenLogTables_AreNativePostgresMonthlyPartitionedTables_AndExpiredPartitionDropsCleanly()
    {
        await using var app = new PostgresApp();
        await using var db = app.CreateDb();

        var parentTables = await db.Database
            .SqlQueryRaw<string>(
                """
                SELECT c.relname AS "Value"
                FROM pg_class c
                JOIN pg_namespace n ON c.relnamespace = n.oid
                WHERE n.nspname = current_schema() AND c.relkind = 'p'
                ORDER BY c.relname
                """)
            .ToListAsync();

        foreach (var expected in LogTableNames.All)
        {
            Assert.Contains(expected, parentTables);
        }

        // Create an old monthly partition (2024-01), insert a row into it, then drop via LogPartitionManager
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "log_access_y2024m01" PARTITION OF "log_access"
            FOR VALUES FROM ('2024-01-01 00:00:00+00') TO ('2024-02-01 00:00:00+00');
            """);

        db.AccessLogs.Add(new EnterpriseAdmin.Api.Modules.Logging.Domain.Entities.AccessLog
        {
            Id = Guid.CreateVersion7(),
            TraceId = "old-partition-trace",
            HttpMethod = "GET",
            RequestPath = "/api/v1/old",
            StatusCode = 200,
            DurationMs = 5,
            CreatedAtUtc = new DateTime(2024, 1, 15, 0, 0, 0, DateTimeKind.Utc)
        });
        await db.SaveChangesAsync();

        using var scope = app.Services.CreateScope();
        var partitionManager = scope.ServiceProvider.GetRequiredService<LogPartitionManager>();
        var reclaimed = await partitionManager.DropExpiredPartitionsAsync(
            db,
            LogTableNames.Access,
            new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        Assert.Equal(1L, reclaimed);
        Assert.False(await db.AccessLogs.AnyAsync(x => x.TraceId == "old-partition-trace"));
    }

    [PostgresFact]
    public async Task AutomaticCollectors_CaptureAllCategoriesWithRedactionAndMultiDimensionalCorrelation()
    {
        await using var app = new PostgresApp();
        using var admin = await app.LoginAsync("sysadmin");
        admin.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/131.0.0.0 Safari/537.36");

        await using var db = app.CreateDb();
        var deptId = await db.Departments.Select(d => d.Id).FirstAsync();
        var menuId = await db.MenuItems.Select(m => m.Id).FirstAsync();
        var sysadmin = await db.Users.SingleAsync(u => u.UserName == "sysadmin");

        // 1. AuthLog automatically captured during LoginAsync + readable via /api/v1/me/auth-history
        var authLogs = await StructuredLogAssertions.WaitForAuthLogsAsync(
            db,
            a => a.UserName == "sysadmin" && a.EventType == AuthLogEventTypes.LoginSuccess,
            expectedCount: 1);
        Assert.NotEmpty(authLogs);
        var myHistory = await admin.GetFromJsonAsync<PagedResult<PersonalAuthHistoryItemDto>>("/api/v1/me/auth-history?page=1&pageSize=10");
        Assert.NotNull(myHistory);
        Assert.True(myHistory!.Total >= 1);

        // 2. Create user with initialPassword -> triggers AccessLog, OperationLog (masked password, localized title, device/IP),
        //    DataChangeLog (Insert), FieldChangeLog (PasswordHash redacted), PolicyHitLog (Allow)
        var userName = $"logtest_{Guid.NewGuid():N}"[..18];
        var secretPassword = "VerySecret!Password99";
        var createRes = await admin.PostAsJsonAsync("/api/v1/users", new
        {
            userName,
            displayName = "日志测试用户",
            email = $"{userName}@example.org",
            initialPassword = secretPassword,
            departmentId = deptId
        });
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
        var createTraceId = createRes.Headers.GetValues("X-Correlation-Id").Single();
        var createdUser = (await createRes.Content.ReadFromJsonAsync<UserSummaryDto>())!;

        var opLogs = await StructuredLogAssertions.WaitForOperationLogsAsync(
            db,
            o => o.TraceId == createTraceId && o.Action == "Users.Create",
            expectedCount: 1);
        var createOp = Assert.Single(opLogs);
        Assert.Equal("新建用户", createOp.LocalizedTitle);
        Assert.Equal(OperationOutcomes.Success, createOp.Outcome);
        Assert.DoesNotContain(secretPassword, createOp.RequestSummary ?? string.Empty);
        Assert.Contains("Chrome", createOp.Browser ?? string.Empty);
        Assert.Equal(DeviceTypes.Desktop, createOp.DeviceType);

        var accessLogs = await StructuredLogAssertions.WaitForAccessLogsAsync(
            db,
            a => a.TraceId == createTraceId && a.RequestPath == "/api/v1/users",
            expectedCount: 1);
        Assert.Single(accessLogs);

        var dataChanges = await StructuredLogAssertions.WaitForDataChangeLogsAsync(
            db,
            d => d.TraceId == createTraceId && d.EntityType == "ApplicationUser" && d.Operation == DataChangeOperations.Insert,
            expectedCount: 1);
        Assert.NotEmpty(dataChanges);

        var fieldChanges = await StructuredLogAssertions.WaitForFieldChangeLogsAsync(
            db,
            f => f.TraceId == createTraceId && f.EntityType == "ApplicationUser",
            expectedCount: 1);
        Assert.NotEmpty(fieldChanges);
        Assert.All(fieldChanges.Where(f => f.FieldName.Contains("Password", StringComparison.OrdinalIgnoreCase)),
            f => Assert.DoesNotContain(secretPassword, f.AfterValue ?? string.Empty));

        // 3. Update user displayName -> DataChangeLog (Update) + FieldChangeLog (Before/After diff)
        var patchRes = await admin.PatchAsJsonAsync($"/api/v1/users/{createdUser.Id}", new { displayName = "日志测试用户-已改名" });
        Assert.Equal(HttpStatusCode.OK, patchRes.StatusCode);
        var displayNameDiffs = await StructuredLogAssertions.WaitForFieldChangeLogsAsync(
            db,
            f => f.EntityId == createdUser.Id.ToString()
                && f.FieldName == "DisplayName"
                && f.AfterValue == "日志测试用户-已改名",
            expectedCount: 1);
        var diff = Assert.Single(displayNameDiffs);
        Assert.Equal("日志测试用户", diff.BeforeValue);

        // 4. Create role & update grants -> PermissionChangeLog captured automatically
        var roleRes = await admin.PostAsJsonAsync("/api/v1/roles", new { name = $"LogRole_{Guid.NewGuid():N}"[..18] });
        Assert.Equal(HttpStatusCode.Created, roleRes.StatusCode);
        var role = (await roleRes.Content.ReadFromJsonAsync<RoleSummaryDto>())!;
        var grantRes = await admin.PutAsJsonAsync($"/api/v1/roles/{role.Id}/grants", new
        {
            role.RowVersion,
            menuIds = new[] { menuId },
            grants = new[] { new { permissionCode = "users.read", scopeType = "Department" } }
        });
        Assert.Equal(HttpStatusCode.OK, grantRes.StatusCode);
        var permChanges = await StructuredLogAssertions.WaitForPermissionChangeLogsAsync(
            db,
            p => p.TargetId == role.Id.ToString(),
            expectedCount: 1);
        Assert.NotEmpty(permChanges);

        // 5. Outbound HTTP call through OutboundHttpLoggingHandler -> OutboundHttpLog with redacted secret
        using (var scope = app.Services.CreateScope())
        {
            var handler = ActivatorUtilities.CreateInstance<OutboundHttpLoggingHandler>(scope.ServiceProvider, "partner-webhook");
            handler.InnerHandler = new StubHttpMessageHandler(_ =>
                new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"status":"ok","token":"resp_secret_456"}""", Encoding.UTF8, "application/json")
                });
            using var outboundClient = new HttpClient(handler);
            using var req = new HttpRequestMessage(HttpMethod.Post, "https://partner.example.test/webhook?apiKey=req_key_123&mode=sync")
            {
                Content = new StringContent("""{"event":"user.created","secret":"body_secret_789"}""", Encoding.UTF8, "application/json")
            };
            req.Headers.Add("Authorization", "Bearer header_secret_000");
            using var resp = await outboundClient.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        }

        var outboundLogs = await StructuredLogAssertions.WaitForOutboundHttpLogsAsync(
            db,
            o => o.TargetHost == "partner.example.test",
            expectedCount: 1);
        var outbound = Assert.Single(outboundLogs);
        Assert.Equal(200, outbound.StatusCode);
        Assert.True(outbound.IsSuccess);
        Assert.DoesNotContain("req_key_123", outbound.TargetUrl);
        Assert.DoesNotContain("body_secret_789", outbound.RequestBodySummary ?? string.Empty);
        Assert.DoesNotContain("resp_secret_456", outbound.ResponseBodySummary ?? string.Empty);
        Assert.DoesNotContain("header_secret_000", outbound.RequestHeadersSummary ?? string.Empty);

        // 5b. SystemEventLog (SignalR realtime push + API query + multi-dimensional correlation)
        using (var scope = app.Services.CreateScope())
        {
            var publisher = scope.ServiceProvider.GetRequiredService<EnterpriseAdmin.Api.Common.Realtime.IRealtimePublisher>();
            await publisher.PublishToUserAsync(sysadmin.Id, "logging", "smoke", new { ok = true });
        }

        var systemEvents = await StructuredLogAssertions.WaitForSystemEventLogsAsync(
            db,
            s => s.EventCategory == SystemEventCategories.RealtimePush && s.EventName.Contains("logging/smoke"),
            expectedCount: 1);
        Assert.NotEmpty(systemEvents);

        var sysEventPage = await admin.GetFromJsonAsync<PagedResult<SystemEventLogDto>>(
            "/api/v1/logging/system-events?category=RealtimePush&page=1&pageSize=10");
        Assert.NotNull(sysEventPage);
        Assert.Contains(sysEventPage!.Items, x => x.EventName.Contains("logging/smoke"));

        // 6. Multi-dimensional correlation API (TraceId + UserId) returns Timeline + FlowGraph
        var corrByTrace = await admin.GetFromJsonAsync<LogCorrelationResultDto>(
            $"/api/v1/logging/correlate?traceId={Uri.EscapeDataString(createTraceId)}");
        Assert.NotNull(corrByTrace);
        Assert.True(corrByTrace!.Summary.TotalEvents >= 3);
        Assert.NotEmpty(corrByTrace.Timeline);
        Assert.NotEmpty(corrByTrace.FlowGraph.Nodes);
        Assert.NotEmpty(corrByTrace.FlowGraph.Edges);

        var corrByUser = await admin.GetFromJsonAsync<LogCorrelationResultDto>(
            $"/api/v1/logging/correlate?userId={sysadmin.Id}");
        Assert.NotNull(corrByUser);
        Assert.True(corrByUser!.Summary.TotalEvents >= 4);

        // 7. Retention preview includes all 10 partitioned logging tables
        var retentionHttp = await admin.PostAsync("/api/v1/system/retention/preview", null);
        Assert.Equal(HttpStatusCode.OK, retentionHttp.StatusCode);
        var retentionRes = await retentionHttp.Content.ReadFromJsonAsync<JsonElement>();
        var tableKeys = retentionRes.GetProperty("tables").EnumerateArray()
            .Select(t => t.GetProperty("tableKey").GetString())
            .ToHashSet(StringComparer.Ordinal);
        foreach (var tableName in LogTableNames.All)
        {
            Assert.Contains(tableName, tableKeys);
        }
    }
}
