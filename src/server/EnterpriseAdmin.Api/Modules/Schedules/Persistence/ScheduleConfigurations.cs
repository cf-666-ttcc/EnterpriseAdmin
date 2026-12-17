using EnterpriseAdmin.Api.Modules.Schedules.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.Schedules.Persistence;

internal sealed class JobScheduleConfiguration : IEntityTypeConfiguration<JobSchedule>
{
    public void Configure(EntityTypeBuilder<JobSchedule> entity)
    {
        entity.ToTable("job_schedules");
        entity.HasKey(s => s.Id);
        entity.Property(s => s.Name).HasMaxLength(160).IsRequired();
        entity.Property(s => s.JobType).HasMaxLength(64).IsRequired();
        entity.Property(s => s.PayloadJson).HasColumnType("jsonb");
        entity.Property(s => s.CronExpression).HasMaxLength(100);
        entity.Property(s => s.Timezone).HasMaxLength(64).IsRequired();
        entity.Property(s => s.PauseReason).HasMaxLength(128);
        entity.Property(s => s.LastRunStatus).HasMaxLength(32);
        entity.Property(s => s.SourceModuleKey).HasMaxLength(64).IsRequired();
        entity.Property(s => s.SourceResourceType).HasMaxLength(64);
        entity.Property(s => s.SourceResourceId).HasMaxLength(128);
        entity.Property(s => s.RowVersion).IsConcurrencyToken();

        entity.HasIndex(s => new { s.Status, s.NextRunAtUtc });
        entity.HasIndex(s => new { s.OwnerId, s.Status, s.NeedsHandover });
        entity.HasIndex(s => new { s.SourceModuleKey, s.Status });
        entity.HasIndex(s => new { s.SourceResourceType, s.SourceResourceId });
    }
}

internal sealed class ScheduleRunConfiguration : IEntityTypeConfiguration<ScheduleRun>
{
    public void Configure(EntityTypeBuilder<ScheduleRun> entity)
    {
        entity.ToTable("schedule_runs");
        entity.HasKey(r => r.Id);
        entity.Property(r => r.RequestKey).HasMaxLength(128);
        entity.Property(r => r.SkipReason).HasMaxLength(64);
        entity.Property(r => r.ErrorMessage).HasMaxLength(1000);
        entity.Property(r => r.CorrelationId).HasMaxLength(128);

        entity.HasOne(r => r.Schedule)
            .WithMany()
            .HasForeignKey(r => r.ScheduleId)
            .OnDelete(DeleteBehavior.Cascade);

        // Hard PostgreSQL uniqueness guarantee against dual-instance / concurrent scans.
        entity.HasIndex(r => new { r.ScheduleId, r.ScheduledAtUtc }).IsUnique();
        entity.HasIndex(r => new { r.ScheduleId, r.RequestKey })
            .IsUnique()
            .HasFilter("\"RequestKey\" IS NOT NULL");
        entity.HasIndex(r => r.JobId);
        entity.HasIndex(r => new { r.ScheduleId, r.CreatedAtUtc, r.Id });
    }
}
