using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Profile.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.Profile.Persistence;

internal sealed class UserPreferenceConfiguration : IEntityTypeConfiguration<UserPreference>
{
    public void Configure(EntityTypeBuilder<UserPreference> entity)
    {
        entity.ToTable("user_preferences");
        entity.HasKey(p => p.Id);
        entity.Property(p => p.Group).HasMaxLength(32).IsRequired();
        entity.Property(p => p.ValuesJson).HasColumnType("jsonb").IsRequired();
        entity.Property(p => p.RowVersion).IsConcurrencyToken();
        entity.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(p => p.UserId)
            .OnDelete(DeleteBehavior.Cascade);
        entity.HasIndex(p => new { p.UserId, p.Group }).IsUnique();
    }
}
