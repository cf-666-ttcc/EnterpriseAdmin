using EnterpriseAdmin.Api.Modules.Transfers.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.Transfers.Persistence;

internal sealed class TransferBatchConfiguration : IEntityTypeConfiguration<TransferBatch>
{
    public void Configure(EntityTypeBuilder<TransferBatch> entity)
    {
        entity.ToTable("transfer_batches");
        entity.HasIndex(b => b.JobId).IsUnique();
        entity.Property(b => b.JobId).IsConcurrencyToken();
        entity.Property(b => b.CompletedAtUtc).IsConcurrencyToken();
    }
}
