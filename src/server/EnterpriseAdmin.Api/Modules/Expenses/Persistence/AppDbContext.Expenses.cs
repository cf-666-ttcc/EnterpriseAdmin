using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Data;

public sealed partial class AppDbContext
{
    public DbSet<ExpenseRequest> ExpenseRequests => Set<ExpenseRequest>();
    public DbSet<ExpenseAction> ExpenseActions => Set<ExpenseAction>();
}
