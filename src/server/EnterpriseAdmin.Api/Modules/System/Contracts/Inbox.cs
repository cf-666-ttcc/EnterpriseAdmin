namespace EnterpriseAdmin.Api.Modules.System.Contracts;

public sealed record NotificationMessage(string Key, Dictionary<string, string> Parameters);

public sealed record StageNotificationCommand(
    Guid RecipientId,
    string Title,
    NotificationMessage? Message,
    string LinkUrl,
    string EventKey,
    DateTime CreatedAtUtc);

public sealed record MarkNotificationReadCommand(Guid UserId, Guid NotificationId, DateTime ReadAtUtc);

public sealed record WithdrawNotificationsCommand(IQueryable<Guid?> NotificationIds, NotificationMessage Message);

public sealed record NotificationRead
{
    public Guid Id { get; init; }
    public DateTime? ReadAtUtc { get; init; }
}

public interface IInbox
{
    Guid Stage(StageNotificationCommand command);
    Task<List<Guid>> GetRecipientsAsync(string eventKey, CancellationToken ct);
    Task MarkReadAsync(MarkNotificationReadCommand command, CancellationToken ct);
    Task WithdrawAsync(WithdrawNotificationsCommand command, CancellationToken ct);
    IQueryable<NotificationRead> ReadTimes { get; }
    Task DeleteExpiredAsync(DateTime before, CancellationToken ct);
}

public interface INotificationReceipts
{
    IQueryable<Guid?> Pending(Guid userId);
    IQueryable<Guid?> Retained { get; }
}
