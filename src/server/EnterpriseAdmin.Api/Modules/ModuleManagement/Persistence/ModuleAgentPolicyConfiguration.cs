using EnterpriseAdmin.Api.Modules.ModuleManagement.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.ModuleManagement.Persistence;

internal sealed class ModuleAgentPolicyConfiguration : IEntityTypeConfiguration<ModuleAgentPolicy>
{
    public void Configure(EntityTypeBuilder<ModuleAgentPolicy> entity)
    {
        entity.ToTable("module_agent_policies");
        entity.HasKey(m => m.ModuleKey);
        entity.Property(m => m.ModuleKey).HasMaxLength(64).IsRequired();
        entity.Property(m => m.IsAiEnabled).IsRequired();
        entity.Property(m => m.AllowReadTools).IsRequired();
        entity.Property(m => m.AllowWriteTools).IsRequired();
        entity.Property(m => m.ForceApprovalForWriteTools).IsRequired();
        entity.Property(m => m.EnableCopilotEntry).IsRequired();
        entity.Property(m => m.DefaultAgentSlug).HasMaxLength(64);
        entity.Property(m => m.DisabledToolNamesJson).HasColumnType("jsonb").IsRequired().HasDefaultValue("[]");
        entity.Property(m => m.PromptInstructions).HasMaxLength(4000);
        entity.Property(m => m.PromptInjectionMode)
            .HasMaxLength(32)
            .IsRequired()
            .HasDefaultValue(Common.Modules.ModuleAgentPromptInjectionModes.ActiveContextAndTools);
        entity.Property(m => m.UpdatedByName).HasMaxLength(100);
        entity.Property(m => m.RowVersion).IsConcurrencyToken();
    }
}
