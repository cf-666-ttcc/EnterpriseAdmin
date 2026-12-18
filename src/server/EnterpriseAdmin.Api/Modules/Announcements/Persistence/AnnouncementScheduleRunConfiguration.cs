using EnterpriseAdmin.Api.Modules.Announcements.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.Announcements.Persistence;

internal sealed class AnnouncementScheduleRunConfiguration : IEntityTypeConfiguration<AnnouncementScheduleRun>
{
    public void Configure(EntityTypeBuilder<AnnouncementScheduleRun> entity)
    {
        entity.ToTable("announcement_schedule_runs");
        entity.HasKey(r => r.Id);
        entity.Property(r => r.Status).HasMaxLength(32).IsRequired();
        entity.Property(r => r.Timezone).HasMaxLength(64).IsRequired();
        entity.Property(r => r.HangfireJobId).HasMaxLength(64);
        entity.Property(r => r.ScheduleTraceId).HasMaxLength(128).IsRequired();
        entity.Property(r => r.ExecutionTraceId).HasMaxLength(128);
        entity.Property(r => r.FailureCode).HasMaxLength(64);
        entity.Property(r => r.FailureSummary).HasMaxLength(500);
        entity.HasOne(r => r.Announcement)
            .WithMany()
            .HasForeignKey(r => r.AnnouncementId)
            .OnDelete(DeleteBehavior.Cascade);
        entity.HasIndex(r => new { r.AnnouncementId, r.CreatedAtUtc, r.Id });
        entity.HasIndex(r => new { r.AnnouncementId, r.ScheduledVersion });
        entity.HasIndex(r => r.DeliveryJobId);
    }
}
