using EnterpriseAdmin.Api.Modules.Announcements.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.Announcements.Persistence;

internal sealed class AnnouncementConfiguration : IEntityTypeConfiguration<Announcement>
{
    public void Configure(EntityTypeBuilder<Announcement> entity)
    {
        entity.ToTable("announcements");
        entity.Property(a => a.Version).IsConcurrencyToken();
        entity.Property(a => a.ScheduleTimezone).HasMaxLength(64);
        entity.Property(a => a.ScheduledJobId).HasMaxLength(64);
        entity.Property(a => a.PublishFailedReason).HasMaxLength(500);
        entity.HasIndex(a => new { a.AuthorId, a.CreatedAtUtc });
        entity.HasIndex(a => a.ScheduledJobId);
    }
}
