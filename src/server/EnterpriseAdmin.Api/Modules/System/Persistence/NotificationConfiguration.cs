using EnterpriseAdmin.Api.Modules.System.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.System.Persistence;

internal sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> entity)
    {
        entity.ToTable("notifications");
        entity.HasKey(n => n.Id);
        entity.Property(n => n.Title).HasMaxLength(200).IsRequired();
        entity.Property(n => n.MessageJson).HasColumnType("jsonb");
        entity.Property(n => n.LinkUrl).HasMaxLength(300);
        entity.Property(n => n.EventKey).HasMaxLength(128);
        entity.HasIndex(n => new { n.RecipientId, n.IsRead, n.CreatedAtUtc });
        entity.HasIndex(n => new { n.RecipientId, n.CreatedAtUtc, n.Id });
        entity.HasIndex(n => new { n.RecipientId, n.EventKey }).IsUnique();
    }
}
