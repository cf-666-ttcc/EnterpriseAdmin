using EnterpriseAdmin.Api.Modules.Organization.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.Organization.Persistence;

internal sealed class UserBatchConfiguration : IEntityTypeConfiguration<UserBatch>
{
    public void Configure(EntityTypeBuilder<UserBatch> entity)
    {
        entity.ToTable("user_batches");
    }
}
