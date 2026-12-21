using System.Reflection;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Middleware;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit;
using EnterpriseAdmin.Api.Modules.Audit.Application;
using EnterpriseAdmin.Api.Modules.Audit.Contracts;
using EnterpriseAdmin.Api.Modules.Audit.Entities;
using EnterpriseAdmin.Api.Modules.Audit.Filters;
using EnterpriseAdmin.Api.Modules.Audit.Persistence;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Dtos;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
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

            // 4. StoredFile status transitions (Active -> Deleted -> Active / Missing) automatically emit FileLog on commit
            channel.Items.Clear();
            var storedFile = new StoredFile
            {
                Id = Guid.CreateVersion7(),
                OwnerId = Guid.CreateVersion7(),
                Purpose = "general",
                OriginalFileName = "contract.pdf",
                ContentType = "application/pdf",
                SizeBytes = 2048,
                StorageKey = "general/contract.pdf",
                Status = "Active",
                CreatedAtUtc = DateTime.UtcNow
            };
            db.Files.Add(storedFile);
            await db.SaveChangesAsync();

            channel.Items.Clear();
            storedFile.Status = "Deleted";
            await db.SaveChangesAsync();
            var deleteFileLog = Assert.Single(channel.Items.OfType<FileLog>());
            Assert.Equal(FileLogActions.Delete, deleteFileLog.Action);
            Assert.Equal(FileLogOutcomes.Success, deleteFileLog.Outcome);
            Assert.Equal(storedFile.Id, deleteFileLog.FileId);

            channel.Items.Clear();
            storedFile.Status = "Active";
            await db.SaveChangesAsync();
            var restoreFileLog = Assert.Single(channel.Items.OfType<FileLog>());
            Assert.Equal(FileLogActions.Restore, restoreFileLog.Action);
            Assert.Equal(FileLogOutcomes.Success, restoreFileLog.Outcome);

            channel.Items.Clear();
            storedFile.Status = "Deleted";
            await db.SaveChangesAsync();
            channel.Items.Clear();
            storedFile.Status = "Missing";
            await db.SaveChangesAsync();
            var missingFileLog = Assert.Single(channel.Items.OfType<FileLog>());
            Assert.Equal(FileLogActions.Restore, missingFileLog.Action);
            Assert.Equal(FileLogOutcomes.Failed, missingFileLog.Outcome);
            Assert.Equal("FILE_CONTENT_MISSING", missingFileLog.FailureCode);

            // 5. Disabling interceptor stops capture
            channel.Items.Clear();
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
    public async Task EfStructuredLogReader_AggregatesAcrossAllEightLogTablesChronologically()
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

        var reader = new EfStructuredLogReader(db);
        var timeline = await reader.GetTraceTimelineAsync(
            new TraceTimelineReadQuery(traceId, MaxPerCategory: 50), CancellationToken.None);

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

    private sealed record FakeOrderDto(Guid Id, string Title);

    private sealed class FakeOrdersController : ControllerBase
    {
        public OkObjectResult Create() => Ok(new FakeOrderDto(Guid.CreateVersion7(), "new"));

        public OkObjectResult Approve(Guid id) => Ok(id);

        public OkResult DownloadResult(Guid id) => Ok();
    }

    [Fact]
    public async Task AutoAuditActionFilter_RecordsAllApiMutationsAndResultDownloads_WithoutManualAttributes()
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

        async Task RunActionAsync(
            string methodName,
            string httpMethod,
            string path,
            RouteData? routeData = null,
            IActionResult? result = null,
            Exception? exception = null,
            bool stageManualSuccessAudit = false)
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
                if (stageManualSuccessAudit)
                {
                    auditWriter.Stage(new AuditEventCommand(
                        Guid.CreateVersion7(), "operator", "orders.create", "Order", "order-1", "Success", "trace-auto-audit"));
                }

                var executed = new ActionExecutedContext(actionContext, [], new FakeOrdersController())
                {
                    Result = result ?? new OkResult(),
                    Exception = exception
                };
                return Task.FromResult(executed);
            });
        }

        // 1. Plain POST returning DTO with Id -> automatically captures action, resourceType, and created ResourceId
        var createdId = Guid.CreateVersion7();
        await RunActionAsync(nameof(FakeOrdersController.Create), "POST", "/api/v1/orders", result: new OkObjectResult(new FakeOrderDto(createdId, "Order #1")));
        var created = Assert.Single(channel.Items.OfType<AuditEvent>());
        Assert.Equal("fakeorders.create", created.Action);
        Assert.Equal("FakeOrders", created.ResourceType);
        Assert.Equal(createdId.ToString(), created.ResourceId);
        Assert.Equal("Success", created.Outcome);

        // 2. POST with route id -> automatically captures route ResourceId
        channel.Items.Clear();
        var orderId = Guid.CreateVersion7();
        var rd = new RouteData();
        rd.Values["id"] = orderId;
        await RunActionAsync(nameof(FakeOrdersController.Approve), "POST", $"/api/v1/orders/{orderId}/approve", rd);
        var approved = Assert.Single(channel.Items.OfType<AuditEvent>());
        Assert.Equal("fakeorders.approve", approved.Action);
        Assert.Equal("FakeOrders", approved.ResourceType);
        Assert.Equal(orderId.ToString(), approved.ResourceId);
        Assert.Equal("Success", approved.Outcome);

        // 3. Business ApiException (non-403) -> automatically captures Failure with failureCode metadata
        channel.Items.Clear();
        await RunActionAsync(
            nameof(FakeOrdersController.Approve),
            "POST",
            $"/api/v1/orders/{orderId}/approve",
            rd,
            exception: ApiException.Conflict("ORDER_CONFLICT", "冲突"));
        var failed = Assert.Single(channel.Items.OfType<AuditEvent>());
        Assert.Equal("Failure", failed.Outcome);
        Assert.Contains("ORDER_CONFLICT", failed.MetadataJson ?? string.Empty);

        // 4. 403 Forbidden ApiException -> deferred to GlobalExceptionHandler (no duplicate)
        channel.Items.Clear();
        await RunActionAsync(
            nameof(FakeOrdersController.Approve),
            "POST",
            $"/api/v1/orders/{orderId}/approve",
            rd,
            exception: ApiException.Forbidden("PERMISSION_DENIED", "无权限"));
        Assert.Empty(channel.Items);

        // 5. Normal GET -> skipped, but GET /api/v1/jobs/{id}/result -> automatically audited
        channel.Items.Clear();
        await RunActionAsync(nameof(FakeOrdersController.Create), "GET", "/api/v1/orders");
        Assert.Empty(channel.Items);

        var jobId = Guid.CreateVersion7();
        var jobRd = new RouteData();
        jobRd.Values["id"] = jobId;
        await RunActionAsync(nameof(FakeOrdersController.DownloadResult), "GET", $"/api/v1/jobs/{jobId}/result", jobRd);
        var downloadAudit = Assert.Single(channel.Items.OfType<AuditEvent>());
        Assert.Equal("fakeorders.downloadresult", downloadAudit.Action);
        Assert.Equal(jobId.ToString(), downloadAudit.ResourceId);

        // A successful operation already audited by its service keeps the precise business event only.
        channel.Items.Clear();
        await RunActionAsync(
            nameof(FakeOrdersController.Create),
            "POST",
            "/api/v1/orders",
            stageManualSuccessAudit: true);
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
    public async Task AutoFileLogFilter_CapturesDownloadPreviewJobResultAndUploadAutomatically()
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

        // 1. Custom controller returning FileContentResult -> automatically captured as Download
        var ctx1 = new DefaultHttpContext { TraceIdentifier = "trace-file-auto" };
        ctx1.Request.Path = "/api/v1/reports/export";
        ctx1.Response.StatusCode = 200;
        httpAccessor.HttpContext = ctx1;

        var fileResult = new FileContentResult([1, 2, 3, 4], "application/pdf") { FileDownloadName = "monthly.pdf" };
        var ac1 = new ActionContext(ctx1, new RouteData(), new ActionDescriptor());
        var executing1 = new ResultExecutingContext(ac1, [], fileResult, new object());
        await filter.OnResultExecutionAsync(executing1, () =>
            Task.FromResult(new ResultExecutedContext(ac1, [], fileResult, new object())));

        var downloadLog = Assert.Single(channel.Items.OfType<FileLog>());
        Assert.Equal(FileLogActions.Download, downloadLog.Action);
        Assert.Equal("monthly.pdf", downloadLog.OriginalFileName);
        Assert.Equal(4, downloadLog.SizeBytes);

        // 2. Preview endpoint with route id -> automatically captured as Preview with FileId
        channel.Items.Clear();
        var fileId = Guid.CreateVersion7();
        var ctx2 = new DefaultHttpContext { TraceIdentifier = "trace-file-preview" };
        ctx2.Request.Path = $"/api/v1/files/{fileId}/preview";
        ctx2.Response.StatusCode = 200;
        httpAccessor.HttpContext = ctx2;
        var previewRd = new RouteData();
        previewRd.Values["id"] = fileId;

        var ac2 = new ActionContext(ctx2, previewRd, new ActionDescriptor());
        var executing2 = new ResultExecutingContext(ac2, [], fileResult, new object());
        await filter.OnResultExecutionAsync(executing2, () =>
            Task.FromResult(new ResultExecutedContext(ac2, [], fileResult, new object())));

        var previewLog = Assert.Single(channel.Items.OfType<FileLog>());
        Assert.Equal(FileLogActions.Preview, previewLog.Action);
        Assert.Equal(fileId, previewLog.FileId);

        // 3. Job result download -> automatically captured as JobResultDownload
        channel.Items.Clear();
        var jobId = Guid.CreateVersion7();
        var ctx3 = new DefaultHttpContext { TraceIdentifier = "trace-job-download" };
        ctx3.Request.Path = $"/api/v1/jobs/{jobId}/result";
        ctx3.Response.StatusCode = 200;
        httpAccessor.HttpContext = ctx3;

        var ac3 = new ActionContext(ctx3, new RouteData(), new ActionDescriptor());
        var executing3 = new ResultExecutingContext(ac3, [], fileResult, new object());
        await filter.OnResultExecutionAsync(executing3, () =>
            Task.FromResult(new ResultExecutedContext(ac3, [], fileResult, new object())));

        var jobLog = Assert.Single(channel.Items.OfType<FileLog>());
        Assert.Equal(FileLogActions.JobResultDownload, jobLog.Action);

        // 4. Upload returning StoredFileDto -> automatically captured as Upload with FileId & Purpose
        channel.Items.Clear();
        var uploadedId = Guid.CreateVersion7();
        var ctx4 = new DefaultHttpContext { TraceIdentifier = "trace-file-upload" };
        ctx4.Request.Method = "POST";
        ctx4.Request.Path = "/api/v1/files";
        ctx4.Request.ContentType = "multipart/form-data; boundary=---test";
        ctx4.Request.Form = new FormCollection([], new FormFileCollection
        {
            new FormFile(new MemoryStream([1, 2, 3]), 0, 3, "file", "spec.pdf") { Headers = new HeaderDictionary(), ContentType = "application/pdf" }
        });
        ctx4.Response.StatusCode = 201;
        httpAccessor.HttpContext = ctx4;

        var uploadResult = new CreatedResult($"/api/v1/files/{uploadedId}", new StoredFileDto(uploadedId, "spec.pdf", "application/pdf", 3, DateTime.UtcNow, "announcement_attachment"));
        var ac4 = new ActionContext(ctx4, new RouteData(), new ActionDescriptor());
        var executing4 = new ResultExecutingContext(ac4, [], uploadResult, new object());
        await filter.OnResultExecutionAsync(executing4, () =>
            Task.FromResult(new ResultExecutedContext(ac4, [], uploadResult, new object())));

        var uploadLog = Assert.Single(channel.Items.OfType<FileLog>());
        Assert.Equal(FileLogActions.Upload, uploadLog.Action);
        Assert.Equal(uploadedId, uploadLog.FileId);
        Assert.Equal("announcement_attachment", uploadLog.Purpose);
        Assert.Equal("spec.pdf", uploadLog.OriginalFileName);
    }
}
