using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.Jobs.Persistence;

internal sealed class RecurringTaskConfiguration : IEntityTypeConfiguration<RecurringTask>
{
    public void Configure(EntityTypeBuilder<RecurringTask> entity)
    {
        entity.ToTable("recurring_tasks");
        entity.HasKey(x => x.Id);
        entity.Property(x => x.TaskKey).HasMaxLength(64).IsRequired();
        entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
        entity.Property(x => x.Description).HasMaxLength(500);
        entity.Property(x => x.TemplateKey).HasMaxLength(100).IsRequired();
        entity.Property(x => x.CronExpression).HasMaxLength(64).IsRequired();
        entity.Property(x => x.Timezone).HasMaxLength(64).IsRequired();
        entity.Property(x => x.PayloadJson).HasMaxLength(4000);
        entity.HasIndex(x => x.TaskKey).IsUnique();
        entity.HasIndex(x => new { x.IsEnabled, x.CreatedAtUtc });
    }
}
