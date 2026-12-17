using EnterpriseAdmin.Api.Modules.ModuleManagement.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.ModuleManagement.Persistence;

internal sealed class ModuleStateConfiguration : IEntityTypeConfiguration<ModuleState>
{
    public void Configure(EntityTypeBuilder<ModuleState> entity)
    {
        entity.ToTable("module_states");
        entity.HasKey(m => m.ModuleKey);
        entity.Property(m => m.ModuleKey).HasMaxLength(64).IsRequired();
        entity.Property(m => m.Status).IsRequired();
        entity.Property(m => m.DesiredStatus).IsRequired();
        entity.Property(m => m.Reason).HasMaxLength(500);
        entity.Property(m => m.DiagnosticsJson).HasColumnType("jsonb");
        entity.Property(m => m.UpdatedByName).HasMaxLength(100);
        entity.Property(m => m.RowVersion).IsConcurrencyToken();
    }
}
