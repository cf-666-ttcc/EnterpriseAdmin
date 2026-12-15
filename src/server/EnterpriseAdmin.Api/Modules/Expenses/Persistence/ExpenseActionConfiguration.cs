using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.Expenses.Persistence;

internal sealed class ExpenseActionConfiguration : IEntityTypeConfiguration<ExpenseAction>
{
    public void Configure(EntityTypeBuilder<ExpenseAction> entity)
    {
        entity.ToTable("expense_actions");
        entity.HasKey(a => a.Id);
        entity.Property(a => a.Action).HasMaxLength(50).IsRequired();
        entity.Property(a => a.ActorName).HasMaxLength(100).IsRequired();
        entity.Property(a => a.Reason).HasMaxLength(1000);
        entity.HasOne(a => a.ExpenseRequest)
            .WithMany(e => e.Actions)
            .HasForeignKey(a => a.ExpenseRequestId)
            .OnDelete(DeleteBehavior.Cascade);
        entity.HasQueryFilter(QueryFilterNames.SoftDelete, a => !a.ExpenseRequest.IsDeleted);
        entity.HasIndex(a => new { a.ExpenseRequestId, a.CreatedAtUtc });
    }
}
