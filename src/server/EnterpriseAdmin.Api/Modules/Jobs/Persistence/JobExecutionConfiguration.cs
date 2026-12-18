using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.Jobs.Persistence;

internal sealed class JobExecutionConfiguration : IEntityTypeConfiguration<JobExecution>
{
    public void Configure(EntityTypeBuilder<JobExecution> entity)
    {
        entity.ToTable("job_executions");
        entity.HasKey(e => e.Id);
        entity.Property(e => e.RetryGeneration).HasDefaultValue(1);
        entity.Property(e => e.AttemptNumber).HasDefaultValue(1);
        entity.Property(e => e.TriggerKind).HasMaxLength(32).IsRequired();
        entity.Property(e => e.HangfireJobId).HasMaxLength(64);
        entity.Property(e => e.Status).HasMaxLength(32).IsRequired();
        entity.Property(e => e.TraceId).HasMaxLength(128).IsRequired();
        entity.Property(e => e.ErrorCode).HasMaxLength(64);
        entity.Property(e => e.ErrorSummary).HasMaxLength(500);
        entity.HasOne(e => e.Job)
            .WithMany()
            .HasForeignKey(e => e.JobId)
            .OnDelete(DeleteBehavior.Cascade);
        entity.HasIndex(e => new { e.JobId, e.StartedAtUtc, e.Id });
        entity.HasIndex(e => new { e.JobId, e.RetryGeneration, e.AttemptNumber });
        entity.HasIndex(e => e.TraceId);
    }
}
