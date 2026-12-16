using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Announcements.Entities;
using EnterpriseAdmin.Api.Modules.System.Contracts;

namespace EnterpriseAdmin.Api.Modules.Announcements.Services;

internal sealed class AnnouncementReceipts(AppDbContext db) : INotificationReceipts
{
    public IQueryable<Guid?> Pending(Guid userId) => db.Set<Recipient>().Where(r =>
        r.UserId == userId && r.NotificationId != null && r.AcknowledgedAtUtc == null &&
        r.Announcement.RequireAcknowledgement && r.Announcement.WithdrawnAtUtc == null).Select(r => r.NotificationId);

    public IQueryable<Guid?> Retained => db.Set<Recipient>().Where(r => r.NotificationId != null).Select(r => r.NotificationId);
}
