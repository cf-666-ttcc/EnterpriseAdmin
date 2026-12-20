using System.Reflection;
using EnterpriseAdmin.Api.Common.Middleware;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit;
using EnterpriseAdmin.Api.Modules.Audit.Entities;
using EnterpriseAdmin.Api.Modules.Audit.Filters;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.System.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EnterpriseAdmin.UnitTests;

public sealed class StructuredLoggingCenterUnitTests
{
    private sealed class StubPolicyProvider(SecurityPolicySnapshot snapshot) : ISecurityPolicyProvider
    {
        public SecurityPolicySnapshot Snapshot { get; set; } = snapshot;

        public Task<SecurityPolicySnapshot> GetSnapshotAsync(CancellationToken ct = default) =>
            Task.FromResult(Snapshot);

        public ValueTask InvalidateAsync(CancellationToken ct = default) => ValueTask.CompletedTask;
    }

    private sealed class CapturingLogChannel : ILogIngestionChannel
    {
        public List<object> Items { get; } = [];
        public int PendingCount => Items.Count;

        public bool Enqueue(object logEntity)
        {
            Items.Add(logEntity);
            return true;
        }
    }

    private static AppDbContext CreateInMemoryDb(string name, params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors)
    {
        var builder = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(name);
        if (interceptors.Length > 0)
        {
            builder.AddInterceptors(interceptors);
        }

        return new AppDbContext(builder.Options);
    }

    [Fact]
    public void LogRedactor_MasksSensitiveFieldsInJsonAndQueryString_AndTruncatesLongStrings()
    {
        var sanitizedQuery = LogRedactor.SanitizeQueryString("?page=1&access_token=abc123&password=secret&q=hello");
        Assert.NotNull(sanitizedQuery);
        Assert.Contains("page=1", sanitizedQuery);
        Assert.Contains("q=hello", sanitizedQuery);
        Assert.Contains("access_token=***", sanitizedQuery);
        Assert.Contains("password=***", sanitizedQuery);
        Assert.DoesNotContain("abc123", sanitizedQuery);
        Assert.DoesNotContain("secret", sanitizedQuery);

        var payloadJson = LogRedactor.SerializeRedactedPayload(new
        {
            user = "alice",
            passwordHash = "HASH_VALUE",
            nested = new { apiKey = "KEY_999", role = "admin" }
        });
        Assert.NotNull(payloadJson);
        Assert.Contains("alice", payloadJson);
        Assert.Contains("admin", payloadJson);
        Assert.DoesNotContain("HASH_VALUE", payloadJson);
        Assert.DoesNotContain("KEY_999", payloadJson);
        Assert.Contains("***", payloadJson);

        var truncated = LogRedactor.Truncate(new string('a', 50), 10);
        Assert.Equal("aaaaaaa...", truncated);
    }

    [Fact]
    public void LogIngestionChannel_DropsWhenSaturated_WithoutBlocking()
    {
        var channel = new LogIngestionChannel(capacity: 100);
        var accepted = 0;
        var dropped = 0;

        for (var i = 0; i < 150; i++)
        {
            var entry = new RequestLog
            {
                Id = Guid.CreateVersion7(),
                TraceId = $"trace-{i}",
                HttpMethod = "POST",
                RequestPath = "/api/v1/test",
                StatusCode = 200,
                DurationMs = 5,
                CreatedAtUtc = DateTime.UtcNow
            };
            if (channel.Enqueue(entry))
            {
                accepted++;
            }
            else
            {
                dropped++;
            }
        }

        Assert.Equal(100, accepted);
        Assert.Equal(50, dropped);
        Assert.Equal(100, channel.PendingCount);
    }

    [Fact]
    public async Task DataDiffInterceptor_CapturesBusinessEntityDiffs_ExcludesSecretsAndLogTables()
    {
        var prevEnabled = DataDiffSaveChangesInterceptor.Enabled;
        DataDiffSaveChangesInterceptor.Enabled = true;
        try
        {
            var channel = new CapturingLogChannel();
            var httpAccessor = new HttpContextAccessor
            {
                HttpContext = new DefaultHttpContext { TraceIdentifier = "trace-diff-01" }
            };
            var interceptor = new DataDiffSaveChangesInterceptor(channel, httpAccessor, TimeProvider.System);
            await using var db = CreateInMemoryDb($"diff-test-{Guid.NewGuid()}", interceptor);

            // 1. Create a business entity (Department) -> should emit Insert diff
            var dept = new Department
            {
                Id = Guid.CreateVersion7(),
                Name = "Engineering",
                Code = "ENG",
                IsActive = true
            };
            db.Departments.Add(dept);
            await db.SaveChangesAsync();

            var createDiff = Assert.Single(channel.Items.OfType<DataDiffLog>());
            Assert.Equal("Department", createDiff.EntityType);
            Assert.Equal(DiffLogOperations.Insert, createDiff.Operation);
            Assert.Equal("trace-diff-01", createDiff.TraceId);

            // 2. Update ApplicationUser including sensitive PasswordHash -> PasswordHash must never appear in ChangesJson
            channel.Items.Clear();
            var user = new ApplicationUser
            {
                Id = Guid.CreateVersion7(),
                UserName = "diffuser",
                DisplayName = "Old Name",
                PasswordHash = "SECRET_HASH_1",
                SecurityStamp = "STAMP_1",
                IsActive = true
            };
            db.Users.Add(user);
            await db.SaveChangesAsync();
            Assert.DoesNotContain("SECRET_HASH_1", channel.Items.OfType<DataDiffLog>().Single().ChangesJson);
            Assert.DoesNotContain("STAMP_1", channel.Items.OfType<DataDiffLog>().Single().ChangesJson);

            channel.Items.Clear();
            user.DisplayName = "New Name";
            user.PasswordHash = "SECRET_HASH_2";
            await db.SaveChangesAsync();

            var updateDiff = Assert.Single(channel.Items.OfType<DataDiffLog>());
            Assert.Equal(DiffLogOperations.Update, updateDiff.Operation);
            Assert.Contains("Old Name", updateDiff.ChangesJson);
            Assert.Contains("New Name", updateDiff.ChangesJson);
            Assert.DoesNotContain("SECRET_HASH_2", updateDiff.ChangesJson);

            // 3. Writing to log tables itself must not trigger recursive diff capture
            channel.Items.Clear();
            db.RequestLogs.Add(new RequestLog
            {
                Id = Guid.CreateVersion7(),
                TraceId = "trace-log-self",
                HttpMethod = "POST",
                RequestPath = "/api/v1/x",
                StatusCode = 200,
                DurationMs = 1,
                CreatedAtUtc = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
            Assert.Empty(channel.Items);

            // 4. Disabling interceptor stops capture
            DataDiffSaveChangesInterceptor.Enabled = false;
            dept.Name = "Engineering Updated";
            await db.SaveChangesAsync();
            Assert.Empty(channel.Items);
        }
        finally
        {
            DataDiffSaveChangesInterceptor.Enabled = prevEnabled;
        }
    }

    [Fact]
    public async Task RequestLoggingMiddleware_RespectsModesAndExcludesSelfLogReads()
    {
        var channel = new CapturingLogChannel();
        var policy = new StubPolicyProvider(SecurityPolicySnapshot.Default with
        {
            RequestLogMode = "mutations_and_errors",
            SlowRequestThresholdMs = 5000
        });

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHttpContextAccessor();
        services.AddSingleton<ILogIngestionChannel>(channel);
        services.AddSingleton<IStructuredLogWriter, StructuredLogWriter>();
        services.AddSingleton<ISecurityPolicyProvider>(policy);
        services.AddSingleton(TimeProvider.System);
        await using var sp = services.BuildServiceProvider();

        var middleware = new RequestLoggingMiddleware(ctx =>
        {
            ctx.Response.StatusCode = ctx.Request.Path.StartsWithSegments("/api/v1/fail") ? 500 : 200;
            return Task.CompletedTask;
        });

        // 1. Normal GET under mutations_and_errors -> skipped
        var ctx1 = new DefaultHttpContext { RequestServices = sp };
        ctx1.Request.Method = "GET";
        ctx1.Request.Path = "/api/v1/users";
        await middleware.InvokeAsync(ctx1);
        Assert.Empty(channel.Items);

        // 2. POST under mutations_and_errors -> recorded
        var ctx2 = new DefaultHttpContext { RequestServices = sp };
        ctx2.Request.Method = "POST";
        ctx2.Request.Path = "/api/v1/users";
        ctx2.Request.QueryString = new QueryString("?token=topsecret&page=1");
        await middleware.InvokeAsync(ctx2);
        var postLog = Assert.Single(channel.Items.OfType<RequestLog>());
        Assert.Equal("POST", postLog.HttpMethod);
        Assert.DoesNotContain("topsecret", postLog.QueryString ?? string.Empty);

        // 3. GET 500 under mutations_and_errors -> recorded
        channel.Items.Clear();
        var ctx3 = new DefaultHttpContext { RequestServices = sp };
        ctx3.Request.Method = "GET";
        ctx3.Request.Path = "/api/v1/fail";
        await middleware.InvokeAsync(ctx3);
        Assert.Single(channel.Items.OfType<RequestLog>());

        // 4. Mode = all records normal GET, but still skips self log-read GET
        channel.Items.Clear();
        policy.Snapshot = policy.Snapshot with { RequestLogMode = "all" };
        var ctx4 = new DefaultHttpContext { RequestServices = sp };
        ctx4.Request.Method = "GET";
        ctx4.Request.Path = "/api/v1/logs/requests";
        await middleware.InvokeAsync(ctx4);
        Assert.Empty(channel.Items);

        var ctx5 = new DefaultHttpContext { RequestServices = sp };
        ctx5.Request.Method = "GET";
        ctx5.Request.Path = "/api/v1/departments";
        await middleware.InvokeAsync(ctx5);
        Assert.Single(channel.Items.OfType<RequestLog>());

        // 5. Mode = off records nothing
        channel.Items.Clear();
        policy.Snapshot = policy.Snapshot with { RequestLogMode = "off" };
        var ctx6 = new DefaultHttpContext { RequestServices = sp };
        ctx6.Request.Method = "POST";
        ctx6.Request.Path = "/api/v1/departments";
        await middleware.InvokeAsync(ctx6);
        Assert.Empty(channel.Items);
    }

    [Fact]
    public async Task TraceTimelineService_AggregatesAcrossAllEightLogTablesChronologically()
    {
        await using var db = CreateInMemoryDb($"trace-timeline-{Guid.NewGuid()}");
        const string traceId = "trace-e2e-888";
        var t0 = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);

        db.LoginLogs.Add(new LoginLog { Id = Guid.CreateVersion7(), UserName = "admin", EventType = LoginEventTypes.LoginSuccess, TraceId = traceId, CreatedAtUtc = t0.AddSeconds(1) });
        db.RequestLogs.Add(new RequestLog { Id = Guid.CreateVersion7(), HttpMethod = "POST", RequestPath = "/api/v1/files", StatusCode = 200, DurationMs = 42, TraceId = traceId, CreatedAtUtc = t0.AddSeconds(2) });
        db.AuditEvents.Add(new AuditEvent { Id = Guid.CreateVersion7(), Action = "users.update", ResourceType = "User", ResourceId = "u1", Outcome = "Success", TraceId = traceId, CreatedAtUtc = t0.AddSeconds(3) });
        db.DataDiffLogs.Add(new DataDiffLog { Id = Guid.CreateVersion7(), EntityType = "User", TableName = "users", EntityId = "u1", Operation = DiffLogOperations.Update, ChangedFieldCount = 2, ChangesJson = "[]", TraceId = traceId, CreatedAtUtc = t0.AddSeconds(4) });
        db.EventLogs.Add(new AppEventLog { Id = Guid.CreateVersion7(), EventType = EventLogTypes.IntegrationEvent, EventName = "users.updated", Direction = EventLogDirections.Published, Status = EventLogStatuses.Succeeded, TraceId = traceId, CreatedAtUtc = t0.AddSeconds(5) });
        db.MessageLogs.Add(new MessageLog { Id = Guid.CreateVersion7(), Channel = MessageLogChannels.InApp, Category = "system", Title = "Updated", Status = MessageLogStatuses.Sent, TraceId = traceId, CreatedAtUtc = t0.AddSeconds(6) });
        db.FileLogs.Add(new FileLog { Id = Guid.CreateVersion7(), OriginalFileName = "doc.pdf", Action = FileLogActions.Upload, Outcome = FileLogOutcomes.Success, SizeBytes = 1024, TraceId = traceId, CreatedAtUtc = t0.AddSeconds(7) });
        db.ExceptionLogs.Add(new ExceptionLog { Id = Guid.CreateVersion7(), Source = ExceptionLogSources.Http, Severity = "Error", ExceptionType = "InvalidOperationException", Message = "boom", TraceId = traceId, CreatedAtUtc = t0.AddSeconds(8) });
        await db.SaveChangesAsync();

        var service = new TraceTimelineService(db);
        var timeline = await service.GetByTraceIdAsync(traceId, CancellationToken.None);

        Assert.Equal(traceId, timeline.TraceId);
        Assert.Equal(8, timeline.TotalCount);
        Assert.Equal(8, timeline.CountsByCategory.Count);
        Assert.Equal(
            ["login", "request", "operation", "diff", "event", "message", "file", "exception"],
            timeline.Entries.Select(e => e.Category).ToArray());
    }

    [Fact]
    public async Task ProductionMenuInitializer_AdoptsLegacyAuditAndLoginMenusUnderDirLogs()
    {
        await using var db = CreateInMemoryDb($"menu-adopt-{Guid.NewGuid()}");

        // Seed legacy top-level menu.audit and menu.login_logs (ParentId == null)
        db.MenuItems.AddRange(
            new MenuItem { Id = Guid.CreateVersion7(), Code = "menu.audit", Type = MenuType.Menu, Title = "审计日志", Path = "/audit", ComponentKey = "AuditLogPage", PermissionCode = AuditModule.Read, SortOrder = 80, IsVisible = true },
            new MenuItem { Id = Guid.CreateVersion7(), Code = "menu.login_logs", Type = MenuType.Menu, Title = "登录日志", Path = "/audit/login-logs", ComponentKey = "LoginLogsPage", PermissionCode = AuditModule.Read, SortOrder = 81, IsVisible = true });
        await db.SaveChangesAsync();

        var result = await ProductionMenuInitializer.EnsureMenusAndBuiltInRoleBindingsAsync(db, DateTime.UtcNow);
        Assert.Empty(result.Conflicts);

        var dirLogs = await db.MenuItems.SingleOrDefaultAsync(m => m.Code == "dir.logs");
        Assert.NotNull(dirLogs);

        var auditMenu = await db.MenuItems.SingleAsync(m => m.Code == "menu.audit");
        var loginMenu = await db.MenuItems.SingleAsync(m => m.Code == "menu.login_logs");
        Assert.Equal(dirLogs!.Id, auditMenu.ParentId);
        Assert.Equal(dirLogs.Id, loginMenu.ParentId);

        var childCodes = await db.MenuItems
            .Where(m => m.ParentId == dirLogs.Id)
            .Select(m => m.Code)
            .ToListAsync();

        foreach (var expected in new[]
        {
            "menu.login_logs", "menu.audit", "menu.exception_logs", "menu.diff_logs",
            "menu.message_logs", "menu.request_logs", "menu.event_logs", "menu.file_logs"
        })
        {
            Assert.Contains(expected, childCodes);
        }
    }

    private sealed class FakeOrdersController : ControllerBase
    {
        public OkResult Create() => Ok();

        [AuditAction("orders.approve", ResourceType = "Order")]
        public OkObjectResult Approve(Guid id) => Ok(id);

        [SkipAutoAudit]
        public OkResult Heartbeat() => Ok();
    }

    [Fact]
    public async Task AutoAuditActionFilter_RecordsFallbackAndAttribute_AndSkipsManualOrOptOut()
    {
        var channel = new CapturingLogChannel();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHttpContextAccessor();
        services.AddSingleton<ILogIngestionChannel>(channel);
        services.AddSingleton<IStructuredLogWriter, StructuredLogWriter>();
        services.AddSingleton(TimeProvider.System);
        await using var sp = services.BuildServiceProvider();
        var structuredWriter = sp.GetRequiredService<IStructuredLogWriter>();

        async Task RunActionAsync(string methodName, string httpMethod, string path, RouteData? routeData = null, bool simulateManualAudit = false)
        {
            await using var db = CreateInMemoryDb($"auto-audit-{Guid.NewGuid()}");
            var auditWriter = new AuditWriter(db, timeProvider: TimeProvider.System);
            var filter = new AutoAuditActionFilter(auditWriter, structuredWriter, TimeProvider.System);

            var httpContext = new DefaultHttpContext { TraceIdentifier = "trace-auto-audit" };
            httpContext.Request.Method = httpMethod;
            httpContext.Request.Path = path;

            var methodInfo = typeof(FakeOrdersController).GetMethod(methodName)!;
            var descriptor = new ControllerActionDescriptor
            {
                ControllerName = "FakeOrders",
                ActionName = methodName,
                ControllerTypeInfo = typeof(FakeOrdersController).GetTypeInfo(),
                MethodInfo = methodInfo
            };

            var actionContext = new ActionContext(httpContext, routeData ?? new RouteData(), descriptor);
            var executing = new ActionExecutingContext(actionContext, [], new Dictionary<string, object?>(), new FakeOrdersController());

            await filter.OnActionExecutionAsync(executing, () =>
            {
                if (simulateManualAudit)
                {
                    auditWriter.Stage(null, "alice", "manual.action", "Order", "1", "Success", "trace-auto-audit");
                }

                var executed = new ActionExecutedContext(actionContext, [], new FakeOrdersController())
                {
                    Result = new OkResult()
                };
                return Task.FromResult(executed);
            });
        }

        // 1. Plain POST without manual IAuditWriter -> automatic fallback AuditEvent
        await RunActionAsync(nameof(FakeOrdersController.Create), "POST", "/api/v1/orders");
        var fallback = Assert.Single(channel.Items.OfType<AuditEvent>());
        Assert.Equal("fakeorders.create", fallback.Action);
        Assert.Equal("FakeOrders", fallback.ResourceType);
        Assert.Equal("Success", fallback.Outcome);

        // 2. [AuditAction] attribute -> uses declared action, resourceType, and route id
        channel.Items.Clear();
        var orderId = Guid.CreateVersion7();
        var rd = new RouteData();
        rd.Values["id"] = orderId;
        await RunActionAsync(nameof(FakeOrdersController.Approve), "POST", $"/api/v1/orders/{orderId}/approve", rd);
        var attrEvent = Assert.Single(channel.Items.OfType<AuditEvent>());
        Assert.Equal("orders.approve", attrEvent.Action);
        Assert.Equal("Order", attrEvent.ResourceType);
        Assert.Equal(orderId.ToString(), attrEvent.ResourceId);

        // 3. Manual IAuditWriter.Stage called -> skips automatic fallback (no duplicate)
        channel.Items.Clear();
        await RunActionAsync(nameof(FakeOrdersController.Create), "POST", "/api/v1/orders", simulateManualAudit: true);
        Assert.Empty(channel.Items);

        // 4. [SkipAutoAudit] -> skipped
        channel.Items.Clear();
        await RunActionAsync(nameof(FakeOrdersController.Heartbeat), "POST", "/api/v1/orders/heartbeat");
        Assert.Empty(channel.Items);

        // 5. GET without [AuditAction] -> skipped
        channel.Items.Clear();
        await RunActionAsync(nameof(FakeOrdersController.Create), "GET", "/api/v1/orders");
        Assert.Empty(channel.Items);
    }

    [Fact]
    public void ExceptionLogLoggerProvider_CapturesLoggedExceptions_Deduplicates_AndExcludesInternalCategories()
    {
        var channel = new CapturingLogChannel();
        var accessor = new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext { TraceIdentifier = "trace-logger-ex" }
        };
        using var provider = new ExceptionLogLoggerProvider(channel, accessor, TimeProvider.System);

        var bizLogger = provider.CreateLogger("EnterpriseAdmin.Api.Modules.Orders.OrderService");
        var ex1 = new InvalidOperationException("Order sync failed");

        // First LogError captures exception
        bizLogger.Log(LogLevel.Error, new EventId(1, "ORDER_SYNC"), "Failed to sync order", ex1, static (s, _) => s);
        var logged = Assert.Single(channel.Items.OfType<ExceptionLog>());
        Assert.Equal("trace-logger-ex", logged.TraceId);
        Assert.Contains("InvalidOperationException", logged.ExceptionType);

        // Same exception logged again -> deduplicated
        bizLogger.Log(LogLevel.Error, new EventId(2, "ORDER_SYNC"), "Rethrown log", ex1, static (s, _) => s);
        Assert.Single(channel.Items.OfType<ExceptionLog>());

        // Pre-marked exception (e.g. from GlobalExceptionHandler) -> skipped
        var ex2 = new TimeoutException("Already handled");
        StructuredExceptionTracker.MarkRecorded(ex2);
        bizLogger.Log(LogLevel.Error, new EventId(3, "TIMEOUT"), "Should not duplicate", ex2, static (s, _) => s);
        Assert.Single(channel.Items.OfType<ExceptionLog>());

        // Excluded internal logger category -> skipped to prevent recursion
        var workerLogger = provider.CreateLogger("EnterpriseAdmin.Api.Modules.Audit.Services.LogIngestionWorker");
        workerLogger.Log(LogLevel.Error, new EventId(4, "WORKER"), "Worker failed", new InvalidOperationException("DB hiccup"), static (s, _) => s);
        Assert.Single(channel.Items.OfType<ExceptionLog>());
    }

    [Fact]
    public async Task AutoFileLogFilter_CapturesFallbackDownload_AndSkipsWhenAlreadyRecorded()
    {
        var channel = new CapturingLogChannel();
        var httpAccessor = new HttpContextAccessor();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHttpContextAccessor>(httpAccessor);
        services.AddSingleton<ILogIngestionChannel>(channel);
        services.AddSingleton<IStructuredLogWriter, StructuredLogWriter>();
        services.AddSingleton(TimeProvider.System);
        await using var sp = services.BuildServiceProvider();
        var writer = sp.GetRequiredService<IStructuredLogWriter>();
        var filter = new AutoFileLogFilter(writer, TimeProvider.System);

        // 1. Custom controller returning FileContentResult -> automatically captured
        var ctx1 = new DefaultHttpContext { TraceIdentifier = "trace-file-auto" };
        ctx1.Request.Path = "/api/v1/reports/export";
        ctx1.Response.StatusCode = 200;
        httpAccessor.HttpContext = ctx1;

        var fileResult = new FileContentResult([1, 2, 3, 4], "application/pdf") { FileDownloadName = "monthly.pdf" };
        var ac1 = new ActionContext(ctx1, new RouteData(), new ActionDescriptor());
        var executing1 = new ResultExecutingContext(ac1, [], fileResult, new object());
        await filter.OnResultExecutionAsync(executing1, () =>
            Task.FromResult(new ResultExecutedContext(ac1, [], fileResult, new object())));

        var fileLog = Assert.Single(channel.Items.OfType<FileLog>());
        Assert.Equal(FileLogActions.Download, fileLog.Action);
        Assert.Equal("monthly.pdf", fileLog.OriginalFileName);
        Assert.Equal(4, fileLog.SizeBytes);

        // 2. If FilesController already wrote a FileLog in this HttpContext -> filter skips (no duplicate)
        channel.Items.Clear();
        var ctx2 = new DefaultHttpContext { TraceIdentifier = "trace-file-explicit" };
        ctx2.Request.Path = "/api/v1/files/123/download";
        ctx2.Response.StatusCode = 200;
        httpAccessor.HttpContext = ctx2;

        writer.EnqueueFile(new FileLog { OriginalFileName = "explicit.pdf", Action = FileLogActions.Download, SizeBytes = 99 });
        Assert.Single(channel.Items.OfType<FileLog>());

        var ac2 = new ActionContext(ctx2, new RouteData(), new ActionDescriptor());
        var executing2 = new ResultExecutingContext(ac2, [], fileResult, new object());
        await filter.OnResultExecutionAsync(executing2, () =>
            Task.FromResult(new ResultExecutedContext(ac2, [], fileResult, new object())));

        // Still only the explicit entry, no duplicate from AutoFileLogFilter
        Assert.Single(channel.Items.OfType<FileLog>());
    }
}
