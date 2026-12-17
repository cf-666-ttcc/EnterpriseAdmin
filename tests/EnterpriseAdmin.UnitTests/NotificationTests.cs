using System.Security.Claims;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Announcements;
using EnterpriseAdmin.Api.Modules.Announcements.Entities;
using EnterpriseAdmin.Api.Modules.Announcements.Jobs;
using EnterpriseAdmin.Api.Modules.Announcements.Services;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.Schedules.Configuration;
using EnterpriseAdmin.Api.Modules.Schedules.Entities;
using EnterpriseAdmin.Api.Modules.Schedules.Services;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using EnterpriseAdmin.Api.Modules.System.Controllers;
using EnterpriseAdmin.Api.Modules.System.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.UnitTests;

public sealed class NotificationTests
{
    private static AppDbContext CreateDb() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    [Theory]
    [InlineData("公告已撤回")]
    [InlineData("您的费用申请已通过审批")]
    [InlineData("{\"Key\":\"announcement.withdrawn\",\"Parameters\":{}}")]
    public async Task Inbox_PreservesLiteralTitlesAndOnlyReturnsRecipientSnapshots(string title)
    {
        await using var db = CreateDb();
        var owner = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var inbox = new NotificationWriter(db, []);
        var literal = inbox.Stage(owner, title, "/notifications", "announcement:ordinary:inbox", now);
        var parameters = new Dictionary<string, string> { ["name"] = "Original" };
        var system = inbox.Stage(owner, new NotificationMessage("schedule.expired", parameters),
            "/operations/schedules", "schedule-expired:private", now);
        parameters["name"] = "Changed";
        inbox.Stage(Guid.NewGuid(), "Private", "/notifications", "announcement:ordinary:inbox", now);
        await db.SaveChangesAsync();

        var controller = new NotificationsController(db, [])
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, owner.ToString())]))
            } }
        };
        var result = await controller.List(1, 10, true, default);
        var page = Assert.IsType<PagedResult<NotificationDto>>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.Equal(2, page.Total);
        var plain = Assert.Single(page.Items, n => n.Id == literal);
        Assert.Equal(title, plain.Title);
        Assert.Null(plain.MessageKey);
        Assert.Empty(plain.MessageParams);
        var message = Assert.Single(page.Items, n => n.Id == system);
        Assert.Empty(message.Title);
        Assert.Equal("schedule.expired", message.MessageKey);
        Assert.Equal("Original", message.MessageParams["name"]);
        Assert.Equal("/operations/schedules", message.LinkUrl);
        var json = JsonSerializer.SerializeToElement(message, JsonSerializerOptions.Web);
        Assert.False(json.TryGetProperty("eventKey", out _));
        Assert.False(json.TryGetProperty("messageJson", out _));
        Assert.Equal("Original", json.GetProperty("messageParams").GetProperty("name").GetString());
        var count = await controller.GetUnreadCount(default);
        Assert.Equal(new UnreadCountDto(2, 0), Assert.IsType<OkObjectResult>(count.Result).Value);
    }

    [Theory]
    [InlineData(true, "announcement.expired")]
    [InlineData(false, "announcement.publishFailed")]
    public async Task ScheduledPublish_SnapshotsTitleAndReasonOnce(bool expired, string key)
    {
        await using var db = CreateDb();
        var title = new string('界', 174) + "「x」\"\n!";
        var item = new Announcement
        {
            Id = Guid.NewGuid(), Version = Guid.NewGuid(), Title = title, ScheduleId = Guid.NewGuid(),
            ScheduledById = Guid.NewGuid(), PublishExpiresAtUtc = expired ? DateTime.UtcNow.AddMinutes(-1) : null
        };
        db.Add(item);
        await db.SaveChangesAsync();
        var job = new BackgroundJob
        {
            Id = Guid.NewGuid(), OwnerId = Guid.NewGuid(),
            PayloadJson = JsonSerializer.Serialize(new ScheduledAnnouncementPayload(item.Id, item.Version))
        };
        var inbox = new NotificationWriter(db, []);
        var auth = new AuthorizationScopeService(db);
        var clock = TimeProvider.System;
        var service = new AnnouncementService(db, auth, new JobQueue(db, new JobWakeupSignal([]), clock),
            new AuditWriter(db), clock, new FileReferences(db, clock), inbox, new AnnouncementQueries(db, auth, inbox));
        await Assert.ThrowsAsync<PermanentJobException>(() => service.ExecuteScheduledPublishAsync(job, default));
        item.Title = "Edited";
        await db.SaveChangesAsync();
        await service.ExecuteScheduledPublishAsync(job, default);
        var row = await db.Notifications.SingleAsync();
        Assert.Equal(item.ScheduledById, row.RecipientId);
        Assert.Equal("/system/announcements", row.LinkUrl);
        var message = JsonSerializer.Deserialize<NotificationMessage>(row.MessageJson!)!;
        Assert.Equal(key, message.Key);
        Assert.Equal(title, message.Parameters["title"]);
        if (expired) Assert.Single(message.Parameters);
        else Assert.Equal("PUBLISHER_INACTIVE", message.Parameters["reasonCode"]);
    }

    [Theory]
    [InlineData(false, 1, "schedule.handlerNotFound")]
    [InlineData(true, 2, "schedule.payloadVersionUnsupported")]
    [InlineData(true, 1, "schedule.expired")]
    public async Task ScheduleScan_UsesDistinctEventsAndNotifiesPublisherOnExpiry(bool registered, int version, string key)
    {
        await using var db = CreateDb();
        var now = DateTime.UtcNow;
        var item = new Announcement { Id = Guid.NewGuid(), AuthorId = Guid.NewGuid(), Title = "Original" };
        var schedule = new JobSchedule
        {
            Id = Guid.NewGuid(), OwnerId = Guid.NewGuid(), ScheduleKind = ScheduleKind.OneShot,
            ExecutionIdentity = ScheduleExecutionIdentity.SystemMaintenance, Name = new string('a', 160),
            JobType = registered ? AnnouncementsModule.ScheduledPublish : new string('b', 64), PayloadVersion = version,
            NextRunAtUtc = now.AddMinutes(-2), ExpiresAtUtc = now.AddMinutes(-1),
            SourceResourceId = item.Id.ToString(), SourceResourceType = AnnouncementsModule.ScheduledResourceType
        };
        item.ScheduleId = schedule.Id;
        db.AddRange(item, schedule);
        await db.SaveChangesAsync();
        var services = new ServiceCollection();
        services.AddSingleton(db);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IInbox>(new NotificationWriter(db, []));
        services.AddSingleton<IAuditWriter>(new AuditWriter(db));
        services.AddSingleton<IAuthorizationScopeService>(new AuthorizationScopeService(db));
        services.AddSingleton<IFileReferences>(new FileReferences(db, TimeProvider.System));
        services.AddSingleton(new JobQueue(db, new JobWakeupSignal([]), TimeProvider.System));
        AnnouncementsModule.Manifest.RegisterServices!(services);
        await using var provider = services.BuildServiceProvider();
        var processor = new ScheduleProcessor(provider.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System,
            Options.Create(new SchedulerOptions()), NullLogger<ScheduleProcessor>.Instance, provider.GetServices<SchedulableJobSpec>());
        Assert.Equal(1, await processor.ScanDueAsync(default));
        Assert.Equal(0, await processor.ScanDueAsync(default));
        var row = await db.Notifications.SingleAsync(n => n.RecipientId == schedule.OwnerId);
        var message = JsonSerializer.Deserialize<NotificationMessage>(row.MessageJson!)!;
        Assert.Equal(key, message.Key);
        Assert.Equal(schedule.Name, message.Parameters["name"]);
        if (!registered) Assert.Equal(schedule.JobType, message.Parameters["jobType"]);
        if (key == "schedule.expired")
        {
            var publisher = await db.Notifications.SingleAsync(n => n.RecipientId == item.AuthorId);
            var expired = JsonSerializer.Deserialize<NotificationMessage>(publisher.MessageJson!)!;
            Assert.Equal("announcement.expired", expired.Key);
            Assert.Equal(item.Title, expired.Parameters["title"]);
        }
    }

    [Fact]
    public async Task ScheduleRun_NotifiesOnlyOnTerminalFailureAndKeepsDiagnosticsInRun()
    {
        await using var db = CreateDb();
        var schedule = new JobSchedule { OwnerId = Guid.NewGuid(), Name = "Q4" };
        var run = new ScheduleRun { Id = Guid.NewGuid(), Schedule = schedule };
        db.Add(run);
        await db.SaveChangesAsync();
        var job = new BackgroundJob { ScheduleRunId = run.Id };
        var coordinator = new ScheduleRuntimeCoordinator(db, new NotificationWriter(db, []), new AuditWriter(db), TimeProvider.System);
        await coordinator.OnJobFinishedAsync(db, job, false, "retry", DateTime.UtcNow, default);
        await db.SaveChangesAsync();
        Assert.Empty(await db.Notifications.ToListAsync());
        job.Status = BackgroundJobStatus.Failed;
        await coordinator.OnJobFinishedAsync(db, job, false, "diagnostic", DateTime.UtcNow, default);
        await db.SaveChangesAsync();
        Assert.Equal("diagnostic", run.ErrorMessage);
        var row = await db.Notifications.SingleAsync();
        Assert.Equal(schedule.OwnerId, row.RecipientId);
        var message = JsonSerializer.Deserialize<NotificationMessage>(row.MessageJson!)!;
        Assert.Equal("schedule.runFailed", message.Key);
        Assert.Equal("Q4", Assert.Single(message.Parameters).Value);
    }
}
