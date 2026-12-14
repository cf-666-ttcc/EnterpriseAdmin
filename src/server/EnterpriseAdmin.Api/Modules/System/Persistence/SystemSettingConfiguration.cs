using EnterpriseAdmin.Api.Modules.System.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.System.Persistence;

internal sealed class SystemSettingConfiguration : IEntityTypeConfiguration<SystemSetting>
{
    public void Configure(EntityTypeBuilder<SystemSetting> entity)
    {
        entity.ToTable("system_settings");
        entity.HasKey(s => s.Key);
        entity.Property(s => s.Key).HasMaxLength(100);
        entity.Property(s => s.Value).HasMaxLength(500).IsRequired();
        entity.Property(s => s.Description).HasMaxLength(300);
    }
}
