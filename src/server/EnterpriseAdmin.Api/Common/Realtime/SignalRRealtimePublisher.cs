using System.Diagnostics;
using EnterpriseAdmin.Api.Modules.Logging.Contracts;
using Microsoft.AspNetCore.SignalR;

namespace EnterpriseAdmin.Api.Common.Realtime;

internal sealed partial class SignalRRealtimePublisher(
    IHubContext<AppRealtimeHub> hubContext,
    TimeProvider timeProvider,
    ILogger<SignalRRealtimePublisher> logger,
    ILogPublisher? logPublisher = null) : IRealtimePublisher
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
        var sw = Stopwatch.StartNew();
        try
        {
            await send();
            sw.Stop();
            logPublisher?.Publish(new SystemEventLogEvent
            {
                EventCategory = SystemEventCategories.RealtimePush,
                EventName = $"{channel}/{eventName}",
                Direction = SystemEventDirections.Sent,
                Status = SystemEventStatuses.Succeeded,
                DurationMs = sw.ElapsedMilliseconds,
                Target = target,
                Summary = $"SignalR 推送成功 (channel={channel}, event={eventName}, target={target})"
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            logPublisher?.Publish(new SystemEventLogEvent
            {
                EventCategory = SystemEventCategories.RealtimePush,
                EventName = $"{channel}/{eventName}",
                Direction = SystemEventDirections.Sent,
                Status = SystemEventStatuses.Failed,
                DurationMs = sw.ElapsedMilliseconds,
                Target = target,
                Summary = $"SignalR 推送失败 (channel={channel}, event={eventName}, target={target})",
                ErrorCode = ex.GetType().Name,
                ErrorMessage = ex.Message
            });
            LogRealtimePushFailed(logger, channel, eventName, target, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Realtime push failed for channel={Channel}, event={Event}, target={Target}.")]
    private static partial void LogRealtimePushFailed(ILogger logger, string channel, string @event, string target, Exception exception);
}
