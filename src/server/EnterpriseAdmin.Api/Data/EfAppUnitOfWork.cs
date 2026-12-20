using EnterpriseAdmin.Api.Common.Persistence;

namespace EnterpriseAdmin.Api.Data;

public sealed class EfAppUnitOfWork(AppDbContext db) : IAppUnitOfWork
{
    public Task<int> SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}
