using EnterpriseAdmin.Api.Modules.Audit.Entities;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using Microsoft.AspNetCore.SignalR;

namespace EnterpriseAdmin.Api.Common.Realtime;

internal sealed partial class SignalRRealtimePublisher(
    IHubContext<AppRealtimeHub> hubContext,
    TimeProvider timeProvider,
    ILogger<SignalRRealtimePublisher> logger,
    IStructuredLogWriter? logWriter = null) : IRealtimePublisher
{
    public Task PublishToUserAsync(
        Guid userId,
        string channel,
        string eventName,
        object? payload = null,
        CancellationToken ct = default)
    {
        var envelope = CreateEnvelope(channel, eventName, payload);
        return SendBestEffortAsync(
            () => hubContext.Clients.User(userId.ToString()).SendAsync(RealtimeHubConstants.ClientEventMethod, envelope, ct),
            channel,
            eventName,
            $"user:{userId}");
    }

    public Task PublishToUsersAsync(
        IEnumerable<Guid> userIds,
        string channel,
        string eventName,
        object? payload = null,
        CancellationToken ct = default)
    {
        var targets = userIds
            .Select(id => id.ToString())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (targets.Length == 0)
        {
            return Task.CompletedTask;
        }

        var envelope = CreateEnvelope(channel, eventName, payload);
        return SendBestEffortAsync(
            () => hubContext.Clients.Users(targets).SendAsync(RealtimeHubConstants.ClientEventMethod, envelope, ct),
            channel,
            eventName,
            $"users:{targets.Length}");
    }

    public Task PublishToGroupAsync(
        string group,
        string channel,
        string eventName,
        object? payload = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(group))
        {
            return Task.CompletedTask;
        }

        var envelope = CreateEnvelope(channel, eventName, payload);
        return SendBestEffortAsync(
            () => hubContext.Clients.Group(group).SendAsync(RealtimeHubConstants.ClientEventMethod, envelope, ct),
            channel,
            eventName,
            $"group:{group}");
    }

    public Task PublishToAllAsync(
        string channel,
        string eventName,
        object? payload = null,
        CancellationToken ct = default)
    {
        var envelope = CreateEnvelope(channel, eventName, payload);
        return SendBestEffortAsync(
            () => hubContext.Clients.All.SendAsync(RealtimeHubConstants.ClientEventMethod, envelope, ct),
            channel,
            eventName,
            "all");
    }

    private RealtimeEvent CreateEnvelope(string channel, string eventName, object? payload) =>
        new(channel, eventName, payload, timeProvider.GetUtcNow().UtcDateTime);

    private async Task SendBestEffortAsync(Func<Task> send, string channel, string eventName, string target)
    {
        // Realtime push runs post-commit; transport failures must not roll back or retry committed business work.
        try
        {
            await send();
            if (logWriter is not null && string.Equals(channel, RealtimeChannels.Notifications, StringComparison.OrdinalIgnoreCase))
            {
                logWriter.EnqueueMessage(new MessageLog
                {
                    Id = Guid.CreateVersion7(),
                    Channel = MessageLogChannels.SignalR,
                    Category = channel,
                    EventKey = $"{channel}.{eventName}",
                    Title = $"SignalR {channel}:{eventName}",
                    RecipientTarget = target,
                    Status = MessageLogStatuses.Sent,
                    CreatedAtUtc = timeProvider.GetUtcNow().UtcDateTime
                });
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogRealtimePushFailed(logger, channel, eventName, target, ex);
            logWriter?.EnqueueMessage(new MessageLog
            {
                Id = Guid.CreateVersion7(),
                Channel = MessageLogChannels.SignalR,
                Category = channel,
                EventKey = $"{channel}.{eventName}",
                Title = $"SignalR {channel}:{eventName}",
                RecipientTarget = target,
                Status = MessageLogStatuses.Failed,
                ErrorMessage = ex.Message,
                CreatedAtUtc = timeProvider.GetUtcNow().UtcDateTime
            });
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Realtime push failed for channel={Channel}, event={Event}, target={Target}.")]
    private static partial void LogRealtimePushFailed(ILogger logger, string channel, string @event, string target, Exception exception);
}
