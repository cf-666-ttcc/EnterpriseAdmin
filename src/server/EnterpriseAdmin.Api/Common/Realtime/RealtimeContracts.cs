namespace EnterpriseAdmin.Api.Common.Realtime;

public static class RealtimeHubConstants
{
    public const string HubPath = "/hubs/realtime";
    public const string ClientEventMethod = "realtime:event";
}

public static class RealtimeChannels
{
    public const string Notifications = "notifications";
    public const string Announcements = "announcements";
    public const string Sessions = "sessions";
}

public sealed record RealtimeEvent(
    string Channel,
    string Event,
    object? Payload,
    DateTime OccurredAtUtc);

public interface IRealtimePublisher
{
    Task PublishToUserAsync(
        Guid userId,
        string channel,
        string eventName,
        object? payload = null,
        CancellationToken ct = default);

    Task PublishToUsersAsync(
        IEnumerable<Guid> userIds,
        string channel,
        string eventName,
        object? payload = null,
        CancellationToken ct = default);

    Task PublishToGroupAsync(
        string group,
        string channel,
        string eventName,
        object? payload = null,
        CancellationToken ct = default);

    Task PublishToAllAsync(
        string channel,
        string eventName,
        object? payload = null,
        CancellationToken ct = default);
}

/// <summary>
/// No-op publisher used as a default when services are constructed directly in unit tests without DI.
/// </summary>
public sealed class NullRealtimePublisher : IRealtimePublisher
{
    public static readonly NullRealtimePublisher Instance = new();

    private NullRealtimePublisher()
    {
    }

    public Task PublishToUserAsync(Guid userId, string channel, string eventName, object? payload = null, CancellationToken ct = default) =>
        Task.CompletedTask;

    public Task PublishToUsersAsync(IEnumerable<Guid> userIds, string channel, string eventName, object? payload = null, CancellationToken ct = default) =>
        Task.CompletedTask;

    public Task PublishToGroupAsync(string group, string channel, string eventName, object? payload = null, CancellationToken ct = default) =>
        Task.CompletedTask;

    public Task PublishToAllAsync(string channel, string eventName, object? payload = null, CancellationToken ct = default) =>
        Task.CompletedTask;
}
