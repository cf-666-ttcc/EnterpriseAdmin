using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.Jobs.Persistence;

internal sealed class BackgroundJobConfiguration : IEntityTypeConfiguration<BackgroundJob>
{
    public void Configure(EntityTypeBuilder<BackgroundJob> entity)
    {
        entity.ToTable("jobs");
        entity.HasKey(j => j.Id);
        entity.Property(j => j.JobType).HasMaxLength(64).IsRequired();
        entity.Property(j => j.DeduplicationKey).HasMaxLength(128);
        entity.Property(j => j.TraceParent).HasMaxLength(128);
        entity.Property(j => j.CorrelationId).HasMaxLength(128);
        entity.Property(j => j.ErrorMessage).HasMaxLength(1000);
        entity.Property(j => j.RowVersion).IsConcurrencyToken();
        entity.HasIndex(j => new { j.Status, j.LeaseUntilUtc, j.CreatedAtUtc });
        entity.HasIndex(j => new { j.OwnerId, j.CreatedAtUtc, j.Id });
        entity.HasIndex(j => j.ScheduleRunId);
        entity.HasIndex(j => new { j.OwnerId, j.JobType, j.DeduplicationKey })
            .IsUnique()
            .HasFilter("\"DeduplicationKey\" IS NOT NULL AND \"Status\" <> 3");
    }
}
