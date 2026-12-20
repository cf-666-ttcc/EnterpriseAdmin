namespace EnterpriseAdmin.Api.Common.Persistence;

/// <summary>
/// Commits the current application operation's tracked changes.
/// The host binds this port to the active database unit of work.
/// </summary>
public interface IAppUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken ct = default);
}
