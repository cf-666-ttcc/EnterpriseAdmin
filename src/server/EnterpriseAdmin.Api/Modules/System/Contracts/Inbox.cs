namespace EnterpriseAdmin.Api.Modules.System.Contracts;

public sealed record NotificationRead
{
    public Guid Id { get; init; }
    public DateTime? ReadAtUtc { get; init; }
}

public interface IInbox
{
    Guid Stage(Guid recipientId, string title, string linkUrl, string eventKey, DateTime utcNow);
    Task MarkReadAsync(Guid userId, Guid notificationId, DateTime now, CancellationToken ct);
    Task WithdrawAsync(IQueryable<Guid?> ids, string title, CancellationToken ct);
    IQueryable<NotificationRead> ReadTimes { get; }
    Task DeleteExpiredAsync(DateTime before, CancellationToken ct);
}

public interface INotificationReceipts
{
    IQueryable<Guid?> Pending(Guid userId);
    IQueryable<Guid?> Retained { get; }
}
