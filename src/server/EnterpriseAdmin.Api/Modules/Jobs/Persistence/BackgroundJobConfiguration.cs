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
        entity.Property(j => j.HangfireJobId).HasMaxLength(64);
        entity.Property(j => j.JobType).HasMaxLength(64).IsRequired();
        entity.Property(j => j.RetryGeneration).HasDefaultValue(1);
        entity.Property(j => j.DeduplicationKey).HasMaxLength(128);
        entity.Property(j => j.CorrelationId).HasMaxLength(128);
        entity.Property(j => j.ErrorMessage).HasMaxLength(1000);
        entity.HasIndex(j => new { j.OwnerId, j.CreatedAtUtc, j.Id });
        entity.HasIndex(j => new { j.OwnerId, j.JobType, j.DeduplicationKey })
            .IsUnique()
            .HasFilter("\"DeduplicationKey\" IS NOT NULL AND \"Status\" <> 3");
    }
}
