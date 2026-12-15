using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.System.Entities;

namespace EnterpriseAdmin.Api.Modules.System.Services;

/// <summary>Stages notifications for the caller's transaction, just like IAuditWriter.Stage.</summary>
public sealed class NotificationWriter(AppDbContext db)
{
    public void Stage(Guid recipientId, string title, string linkUrl, string eventKey, DateTime utcNow)
    {
        db.Notifications.Add(new Notification
        {
            Id = Guid.CreateVersion7(),
            RecipientId = recipientId,
            Title = title,
            LinkUrl = linkUrl,
            EventKey = eventKey,
            CreatedAtUtc = utcNow
        });
    }
}
