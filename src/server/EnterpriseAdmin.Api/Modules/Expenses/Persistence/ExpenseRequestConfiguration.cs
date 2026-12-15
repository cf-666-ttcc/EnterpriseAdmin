using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.Expenses.Persistence;

internal sealed class ExpenseRequestConfiguration : IEntityTypeConfiguration<ExpenseRequest>
{
    public void Configure(EntityTypeBuilder<ExpenseRequest> entity)
    {
        entity.ToTable("expense_requests", table => table.HasCheckConstraint(
            "CK_expense_requests_import_source",
            "(\"ImportJobId\" IS NULL AND \"ImportRowNumber\" IS NULL) OR " +
            "(\"ImportJobId\" IS NOT NULL AND \"ImportRowNumber\" IS NOT NULL AND \"ImportRowNumber\" > 0)"));
        entity.HasIndex(e => new { e.ImportJobId, e.ImportRowNumber })
            .IsUnique()
            .HasFilter("\"ImportJobId\" IS NOT NULL AND \"IsDeleted\" = false");
        entity.HasKey(e => e.Id);
        entity.Property(e => e.Amount).HasPrecision(18, 2);
        entity.Property(e => e.Currency).HasMaxLength(8).IsRequired();
        entity.Property(e => e.Reason).HasMaxLength(1000).IsRequired();
        entity.Property(e => e.RowVersion).IsConcurrencyToken();
        entity.Property(e => e.IsDeleted).HasDefaultValue(false);
        entity.HasQueryFilter(QueryFilterNames.SoftDelete, e => !e.IsDeleted);
        entity.HasOne(e => e.Applicant)
            .WithMany()
            .HasForeignKey(e => e.ApplicantId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne(e => e.DepartmentSnapshot)
            .WithMany()
            .HasForeignKey(e => e.DepartmentIdSnapshot)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(e => new { e.Status, e.DepartmentIdSnapshot, e.CreatedAtUtc });
        entity.HasIndex(e => new { e.ApplicantId, e.CreatedAtUtc });
        entity.HasIndex(e => new { e.CreatedAtUtc, e.Id });
        entity.HasIndex(e => new { e.Currency, e.Status });
    }
}
