using System.Security.Claims;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Realtime;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Announcements.Entities;
using EnterpriseAdmin.Api.Modules.Announcements.Services;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Organization.Persistence;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System.Application;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using EnterpriseAdmin.Api.Modules.System.Controllers;
using EnterpriseAdmin.Api.Modules.System.Dtos;
using EnterpriseAdmin.Api.Modules.System.Persistence;
using EnterpriseAdmin.Api.Modules.System.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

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
        var literal = inbox.Stage(new StageNotificationCommand(
            owner, title, null, "/notifications", "announcement:ordinary:inbox", now));
        var parameters = new Dictionary<string, string> { ["name"] = "Original" };
        var system = inbox.Stage(new StageNotificationCommand(
            owner,
            string.Empty,
            new NotificationMessage("announcement.expired", parameters),
            "/system/announcements",
            "announcement-expired:private",
            now));
        parameters["name"] = "Changed";
        inbox.Stage(new StageNotificationCommand(
            Guid.NewGuid(), "Private", null, "/notifications", "announcement:ordinary:inbox", now));
        await db.SaveChangesAsync();

        var controller = new NotificationsController(
            new NotificationService(
                new EfNotificationStore(db, []),
                TimeProvider.System,
                NullRealtimePublisher.Instance))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, owner.ToString())]))
                }
            }
        };
        var result = await controller.List(new NotificationListQuery(1, 10, true), default);
        var page = Assert.IsType<PagedResult<NotificationDto>>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.Equal(2, page.Total);
        var plain = Assert.Single(page.Items, n => n.Id == literal);
        Assert.Equal(title, plain.Title);
        Assert.Null(plain.MessageKey);
        Assert.Empty(plain.MessageParams);
        var message = Assert.Single(page.Items, n => n.Id == system);
        Assert.Empty(message.Title);
        Assert.Equal("announcement.expired", message.MessageKey);
        Assert.Equal("Original", message.MessageParams["name"]);
        Assert.Equal("/system/announcements", message.LinkUrl);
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
        var scheduledVersion = Guid.NewGuid();
        var item = new Announcement
        {
            Id = Guid.NewGuid(),
            Version = scheduledVersion,
            Title = title,
            ScheduledAtUtc = DateTime.UtcNow.AddMinutes(-5),
            ScheduledJobId = "hg-1",
            ScheduledById = Guid.NewGuid(),
            PublishExpiresAtUtc = expired ? DateTime.UtcNow.AddMinutes(-1) : null
        };
        db.Add(item);
        await db.SaveChangesAsync();

        var inbox = new NotificationWriter(db, []);
        var auth = new AuthorizationScopeService(db);
        var clock = TimeProvider.System;
        var hangfire = new StubBackgroundJobClient();
        var service = new AnnouncementService(
            db,
            auth,
            new UserJobDispatcher(db, hangfire, clock),
            hangfire,
            new AuditWriter(db),
            clock,
            new FileReferences(db, clock),
            inbox,
            new AnnouncementQueries(db, auth, inbox),
            new EfAudienceDirectory(db),
            new EfUserDirectoryReader(db),
            new EfUserDirectoryReader(db));

        await service.ExecuteScheduledPublishAsync(new ExecuteScheduledAnnouncementCommand(item.Id, scheduledVersion), default);
        item.Title = "Edited";
        await db.SaveChangesAsync();
        await service.ExecuteScheduledPublishAsync(new ExecuteScheduledAnnouncementCommand(item.Id, scheduledVersion), default);

        var row = await db.Notifications.SingleAsync();
        Assert.Equal(item.ScheduledById, row.RecipientId);
        Assert.Equal("/system/announcements", row.LinkUrl);
        var message = JsonSerializer.Deserialize<NotificationMessage>(row.MessageJson!)!;
        Assert.Equal(key, message.Key);
        Assert.Equal(title, message.Parameters["title"]);
        if (expired) Assert.Single(message.Parameters);
        else Assert.Equal("PUBLISHER_INACTIVE", message.Parameters["reasonCode"]);
    }
}
