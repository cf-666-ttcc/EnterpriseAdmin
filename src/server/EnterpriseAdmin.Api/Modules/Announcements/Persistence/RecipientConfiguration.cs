using EnterpriseAdmin.Api.Modules.Announcements.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.Announcements.Persistence;

internal sealed class RecipientConfiguration : IEntityTypeConfiguration<Recipient>
{
    public void Configure(EntityTypeBuilder<Recipient> entity)
    {
        entity.ToTable("announcement_recipients");
        entity.HasKey(r => new { r.AnnouncementId, r.Version, r.Channel, r.UserId });
        entity.HasOne(r => r.Announcement).WithMany().HasForeignKey(r => r.AnnouncementId);
        entity.HasIndex(r => r.NotificationId).IsUnique();
        entity.HasIndex(r => new { r.UserId, r.AcknowledgedAtUtc });
    }
}
