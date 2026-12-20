using EnterpriseAdmin.Api.Common.Realtime;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using EnterpriseAdmin.Api.Modules.System.Services;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace EnterpriseAdmin.UnitTests;

public sealed class RealtimeTests
{
    [Fact]
    public async Task SignalRRealtimePublisher_DeduplicatesUsers_And_FormatsEnvelope()
    {
        var clientProxy = new FakeClientProxy();
        var clients = new FakeHubClients(clientProxy);
        var hubContext = new FakeHubContext(clients);
        var now = new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero);
        var publisher = new SignalRRealtimePublisher(
            hubContext,
            new FakeTimeProvider(now),
            NullLogger<SignalRRealtimePublisher>.Instance);

        var userA = Guid.NewGuid();
        var userB = Guid.NewGuid();
        await publisher.PublishToUsersAsync(
            [userA, userB, userA],
            RealtimeChannels.Notifications,
            "received",
            new { title = "Hello" });

        var call = Assert.Single(clientProxy.Sent);
        Assert.Equal(RealtimeHubConstants.ClientEventMethod, call.Method);
        Assert.Equal([userA.ToString(), userB.ToString()], clients.LastUsers);
        var envelope = Assert.IsType<RealtimeEvent>(Assert.Single(call.Args));
        Assert.Equal(RealtimeChannels.Notifications, envelope.Channel);
        Assert.Equal("received", envelope.Event);
        Assert.Equal(now.UtcDateTime, envelope.OccurredAtUtc);
    }

    [Fact]
    public async Task SignalRRealtimePublisher_DoesNotThrow_WhenTransportFailsPostCommit()
    {
        var clientProxy = new FakeClientProxy { ThrowOnSend = new InvalidOperationException("socket closed") };
        var hubContext = new FakeHubContext(new FakeHubClients(clientProxy));
        var publisher = new SignalRRealtimePublisher(
            hubContext,
            TimeProvider.System,
            NullLogger<SignalRRealtimePublisher>.Instance);

        await publisher.PublishToUserAsync(Guid.NewGuid(), RealtimeChannels.Notifications, "received", new { title = "Test" });
        await publisher.PublishToGroupAsync("   ", RealtimeChannels.Announcements, "delivered");
        Assert.Empty(clientProxy.Sent);
    }

    [Fact]
    public async Task NotificationCommitInterceptor_BatchesByMessage_And_PushesAfterSave()
    {
        var spy = new SpyRealtimePublisher();
        var interceptor = new NotificationCommitInterceptor(spy);
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .AddInterceptors(interceptor)
            .Options;

        await using var db = new AppDbContext(options);
        var inbox = new NotificationWriter(db, []);
        var user1 = Guid.NewGuid();
        var user2 = Guid.NewGuid();
        var now = new DateTime(2026, 12, 18, 4, 0, 0, DateTimeKind.Utc);

        inbox.Stage(new StageNotificationCommand(user1, "全员公告", null, "/notifications?announcement=1", "announcement:v1:inbox", now));
        inbox.Stage(new StageNotificationCommand(user2, "全员公告", null, "/notifications?announcement=1", "announcement:v1:inbox", now));
        inbox.Stage(new StageNotificationCommand(
            user1,
            string.Empty,
            new NotificationMessage("expense.submitted", new() { ["amount"] = "100" }),
            "/expenses/9",
            "exp:9",
            now));

        Assert.Empty(spy.Published);
        await db.SaveChangesAsync();

        Assert.Equal(2, spy.Published.Count);
        var announcementPush = Assert.Single(spy.Published, p => p.UserIds.Count == 2);
        Assert.Equal(RealtimeChannels.Notifications, announcementPush.Channel);
        Assert.Equal("received", announcementPush.Event);
        var announcementPayload = Assert.IsType<RealtimeNotificationPayload>(announcementPush.Payload);
        Assert.Equal("全员公告", announcementPayload.Title);
        Assert.Null(announcementPayload.NotificationId);

        var expensePush = Assert.Single(spy.Published, p => p.UserIds.Count == 1);
        var expensePayload = Assert.IsType<RealtimeNotificationPayload>(expensePush.Payload);
        Assert.Equal("expense.submitted", expensePayload.MessageKey);
        Assert.Equal("100", expensePayload.MessageParams["amount"]);
        Assert.NotNull(expensePayload.NotificationId);
    }

    private sealed class SpyRealtimePublisher : IRealtimePublisher
    {
        public List<(IReadOnlyList<Guid> UserIds, string Channel, string Event, object? Payload)> Published { get; } = [];

        public Task PublishToUserAsync(Guid userId, string channel, string @event, object? payload = null, CancellationToken ct = default)
        {
            Published.Add(([userId], channel, @event, payload));
            return Task.CompletedTask;
        }

        public Task PublishToUsersAsync(IEnumerable<Guid> userIds, string channel, string @event, object? payload = null, CancellationToken ct = default)
        {
            Published.Add((userIds.Distinct().ToList(), channel, @event, payload));
            return Task.CompletedTask;
        }

        public Task PublishToGroupAsync(string group, string channel, string @event, object? payload = null, CancellationToken ct = default) =>
            Task.CompletedTask;

        public Task PublishToAllAsync(string channel, string @event, object? payload = null, CancellationToken ct = default) =>
            Task.CompletedTask;
    }

    private sealed class FakeClientProxy : IClientProxy
    {
        public Exception? ThrowOnSend { get; init; }
        public List<(string Method, object?[] Args)> Sent { get; } = [];

        public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
        {
            if (ThrowOnSend is not null) throw ThrowOnSend;
            Sent.Add((method, args));
            return Task.CompletedTask;
        }
    }

    private sealed class FakeHubClients(IClientProxy proxy) : IHubClients
    {
        public IReadOnlyList<string> LastUsers { get; private set; } = [];
        public IClientProxy All => proxy;
        public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => proxy;
        public IClientProxy Client(string connectionId) => proxy;
        public IClientProxy Clients(IReadOnlyList<string> connectionIds) => proxy;
        public IClientProxy Group(string groupName) => proxy;
        public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => proxy;
        public IClientProxy Groups(IReadOnlyList<string> groupNames) => proxy;
        public IClientProxy User(string userId) => proxy;

        public IClientProxy Users(IReadOnlyList<string> userIds)
        {
            LastUsers = userIds;
            return proxy;
        }
    }

    private sealed class FakeHubContext(IHubClients clients) : IHubContext<AppRealtimeHub>
    {
        public IHubClients Clients { get; } = clients;
        public IGroupManager Groups => throw new NotSupportedException();
    }
}
