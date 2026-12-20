using System.ComponentModel.DataAnnotations;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.IntegrationEvents;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs;
using EnterpriseAdmin.Api.Modules.Jobs.Configuration;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Controllers;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Organization.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace EnterpriseAdmin.UnitTests;

public sealed class HangfireAndCapOptionsTests
{
    [Theory]
    [InlineData("InMemory", "PostgreSql", true)]
    [InlineData("RabbitMQ", "PostgreSql", true)]
    [InlineData("Kafka", "PostgreSql", false)]
    [InlineData("InMemory", "SqlServer", false)]
    public void EventBusOptions_Validate_EnforcesSupportedTransportAndStorage(
        string transport,
        string storage,
        bool expectedValid)
    {
        var options = new EventBusOptions
        {
            Transport = transport,
            Storage = storage
        };

        var results = new List<ValidationResult>();
        var valid = Validator.TryValidateObject(options, new ValidationContext(options), results, validateAllProperties: true);
        Assert.Equal(expectedValid, valid);
    }

    [Theory]
    [InlineData("PostgreSql", "/hangfire", true)]
    [InlineData("InMemory", "/ops/hangfire", true)]
    [InlineData("Redis", "/hangfire", false)]
    [InlineData("PostgreSql", "hangfire", false)]
    public void HangfireOptions_Validate_EnforcesStorageAndLeadingSlash(
        string storage,
        string dashboardPath,
        bool expectedValid)
    {
        var options = new HangfireOptions
        {
            Storage = storage,
            DashboardPath = dashboardPath
        };

        var results = new List<ValidationResult>();
        var valid = Validator.TryValidateObject(options, new ValidationContext(options), results, validateAllProperties: true);
        Assert.Equal(expectedValid, valid);
    }
}

public sealed class RecurringTaskServiceUnitTests
{
    private static AppDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"recurring-unit-{Guid.NewGuid():N}")
            .Options;
        return new AppDbContext(options);
    }

    private sealed class FakeHandler(string key = "positions.export") : IRecurringTaskHandler
    {
        public int Calls { get; private set; }
        public RecurringTaskTemplateDescriptor Descriptor { get; } = new(
            key, "测试模板", "测试描述", "0 2 * * *", """{"isActive":true}""", JobsModule.ModuleKey);

        public Task ExecuteAsync(RecurringTaskExecutionContext context, CancellationToken ct)
        {
            Calls++;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public void CronHelper_Validates5FieldCron_AndComputesNextUtcInTimezone()
    {
        Assert.True(CronHelper.TryValidate("*/10 * * * *", out _));
        Assert.True(CronHelper.TryValidate("0 2 * * 1-5", out _));
        Assert.False(CronHelper.TryValidate("* * *", out _));
        Assert.False(CronHelper.TryValidate("60 * * * *", out _));
        Assert.False(CronHelper.TryValidate("0 25 * * *", out _));
        Assert.False(CronHelper.TryValidate("* * * * 8", out _));

        // 2026-12-18 01:30 Asia/Shanghai = 2026-12-17 17:30Z -> next 02:00 Asia/Shanghai is 2026-12-17 18:00Z
        var next = CronHelper.TryGetNextOccurrenceUtc(
            "0 2 * * *",
            "Asia/Shanghai",
            new DateTime(2026, 12, 17, 17, 30, 0, DateTimeKind.Utc));
        Assert.Equal(new DateTime(2026, 12, 17, 18, 0, 0, DateTimeKind.Utc), next);
    }

    [Fact]
    public async Task RecurringTaskService_CrudToggleTriggerAndBuiltInProtection_SyncsHangfire()
    {
        await using var db = CreateDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 18, 6, 0, 0, TimeSpan.Zero));
        var userId = Guid.CreateVersion7();
        db.Users.Add(new ApplicationUser { Id = userId, UserName = "sysadmin", DisplayName = "系统管理员" });
        await db.SaveChangesAsync();

        var manager = new StubRecurringJobManager();
        var handler = new FakeHandler();
        var service = new RecurringTaskService(db, manager, [handler], new AuditWriter(db), clock, new EfUserDirectoryReader(db));

        // 1. Validation checks
        await Assert.ThrowsAsync<ApiException>(() => service.CreateAsync(
            new CreateRecurringTaskCommand(new CreateRecurringTaskRequest("BadKey!", "Bad", null, handler.Descriptor.TemplateKey, "0 2 * * *", "UTC", "{}"), userId, "trace-1"), default));
        await Assert.ThrowsAsync<ApiException>(() => service.CreateAsync(
            new CreateRecurringTaskCommand(new CreateRecurringTaskRequest("valid.key", "Bad Cron", null, handler.Descriptor.TemplateKey, "99 * * *", "UTC", "{}"), userId, "trace-2"), default));
        await Assert.ThrowsAsync<ApiException>(() => service.CreateAsync(
            new CreateRecurringTaskCommand(new CreateRecurringTaskRequest("valid.key", "Bad JSON", null, handler.Descriptor.TemplateKey, "0 2 * * *", "UTC", "[1,2]"), userId, "trace-3"), default));

        // 2. Create -> synced to Hangfire
        var created = await service.CreateAsync(
            new CreateRecurringTaskCommand(
                new CreateRecurringTaskRequest("daily.export", "每日导出", "说明", handler.Descriptor.TemplateKey, "0 2 * * *", "Asia/Shanghai", """{"isActive":true}""", true),
                userId, "trace-4"), default);
        Assert.True(manager.Registered.ContainsKey("daily.export"));
        Assert.Equal("0 2 * * *", manager.Registered["daily.export"].Cron);

        // Duplicate key -> 409
        var dupEx = await Assert.ThrowsAsync<ApiException>(() => service.CreateAsync(
            new CreateRecurringTaskCommand(new CreateRecurringTaskRequest("daily.export", "重复", null, handler.Descriptor.TemplateKey, "0 2 * * *", "UTC", "{}"), userId, "trace-5"), default));
        Assert.Equal(409, dupEx.StatusCode);

        // 3. Toggle off -> removes from Hangfire & blocks trigger
        await service.ToggleAsync(new ToggleRecurringTaskCommand(created.Id, false, userId, "trace-6"), default);
        Assert.False(manager.Registered.ContainsKey("daily.export"));
        var disabledTrigger = await Assert.ThrowsAsync<ApiException>(() => service.TriggerAsync(
            new RecurringTaskActionCommand(created.Id, userId, "trace-7"), default));
        Assert.Equal("RECURRING_TASK_DISABLED", disabledTrigger.Code);

        // 4. Toggle on + trigger -> triggers Hangfire & updates timestamp
        await service.ToggleAsync(new ToggleRecurringTaskCommand(created.Id, true, userId, "trace-8"), default);
        await service.TriggerAsync(new RecurringTaskActionCommand(created.Id, userId, "trace-9"), default);
        Assert.Single(manager.Triggered, "daily.export");

        // 5. Built-in task cannot be deleted; custom task can be deleted cleanly
        var builtIn = new RecurringTask
        {
            Id = Guid.CreateVersion7(),
            TaskKey = "builtin.cleanup",
            Name = "内置任务",
            TemplateKey = handler.Descriptor.TemplateKey,
            CronExpression = "*/10 * * * *",
            Timezone = "UTC",
            IsEnabled = true,
            IsBuiltIn = true,
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
            UpdatedAtUtc = clock.GetUtcNow().UtcDateTime
        };
        db.RecurringTasks.Add(builtIn);
        await db.SaveChangesAsync();

        var builtInDel = await Assert.ThrowsAsync<ApiException>(() => service.DeleteAsync(
            new RecurringTaskActionCommand(builtIn.Id, userId, "trace-10"), default));
        Assert.Equal("BUILTIN_TASK_PROTECTED", builtInDel.Code);

        await service.DeleteAsync(new RecurringTaskActionCommand(created.Id, userId, "trace-11"), default);
        Assert.False(await db.RecurringTasks.AnyAsync(x => x.Id == created.Id));
        Assert.Contains("daily.export", manager.Removed);
    }
}
