namespace EnterpriseAdmin.Api.Modules.System.Contracts;

public sealed record NotificationMessage(string Key, Dictionary<string, string> Parameters);

public sealed record NotificationRead
{
    public Guid Id { get; init; }
    public DateTime? ReadAtUtc { get; init; }
}

public interface IInbox
{
    Guid Stage(Guid recipientId, string title, string linkUrl, string eventKey, DateTime utcNow);
    Guid Stage(Guid recipientId, NotificationMessage message, string linkUrl, string eventKey, DateTime utcNow);
    Task<List<Guid>> GetRecipientsAsync(string eventKey, CancellationToken ct);
    Task MarkReadAsync(Guid userId, Guid notificationId, DateTime now, CancellationToken ct);
    Task WithdrawAsync(IQueryable<Guid?> ids, NotificationMessage message, CancellationToken ct);
    IQueryable<NotificationRead> ReadTimes { get; }
    Task DeleteExpiredAsync(DateTime before, CancellationToken ct);
}

public interface INotificationReceipts
{
    IQueryable<Guid?> Pending(Guid userId);
    IQueryable<Guid?> Retained { get; }
}
