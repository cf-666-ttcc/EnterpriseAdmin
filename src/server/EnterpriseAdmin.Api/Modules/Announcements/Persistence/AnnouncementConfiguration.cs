using EnterpriseAdmin.Api.Modules.Announcements.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.Announcements.Persistence;

internal sealed class AnnouncementConfiguration : IEntityTypeConfiguration<Announcement>
{
    public void Configure(EntityTypeBuilder<Announcement> entity)
    {
        entity.ToTable("announcements");
        entity.Property(a => a.Version).IsConcurrencyToken();
        entity.HasIndex(a => new { a.AuthorId, a.CreatedAtUtc });
    }
}
