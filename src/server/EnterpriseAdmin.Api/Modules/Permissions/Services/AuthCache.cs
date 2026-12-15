using System.Data.Common;
using System.Runtime.CompilerServices;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.Api.Modules.Permissions.Services;

public interface IAuthCacheInvalidator
{
    ValueTask InvalidateAsync();
    ValueTask InvalidateAsync(IReadOnlySet<string> tags);
}

public sealed class AuthCache(HybridCache cache) : IAuthCacheInvalidator
{
    private const string Tag = "authorization";
    internal const string Departments = "auth:departments";
    internal const string Menus = "auth:menus";
    internal static string User(Guid id) => $"auth:user:{id:N}";
    internal static string Role(Guid id) => $"auth:role:{id:N}";

    private readonly Lock _gate = new();
    private readonly Dictionary<string, long> _versions = new(StringComparer.Ordinal);
    private long _generation;
    private long _reset;
    internal long Generation => Volatile.Read(ref _generation);

    public ValueTask InvalidateAsync() => InvalidateAsync(new HashSet<string> { Tag });

    public ValueTask InvalidateAsync(IReadOnlySet<string> tags)
    {
        lock (_gate)
        {
            var version = ++_generation;
            // Bound change tracking independently of the number of accounts ever edited.
            if (tags.Contains(Tag) || _versions.Count + tags.Count > 16_384)
            {
                _versions.Clear();
                _reset = version;
                return cache.RemoveByTagAsync(Tag);
            }
            foreach (var tag in tags) _versions[tag] = version;
        }
        return cache.RemoveByTagAsync(tags);
    }

    internal long Version(ReadOnlySpan<string> tags)
    {
        lock (_gate)
        {
            var version = _reset;
            foreach (var tag in tags) version = Math.Max(version, _versions.GetValueOrDefault(tag));
            return version;
        }
    }

    internal async Task<T> ReadAsync<T>(string key, string[] tags, Func<CancellationToken, Task<T>> load, CancellationToken ct)
    {
        long version;
        T value;
        do
        {
            version = Version(tags);
            ct.ThrowIfCancellationRequested();
            // An in-flight read can populate only its pre-commit key. Keep its DbContext alive until it finishes.
            value = await cache.GetOrCreateAsync<T>($"auth:{version}:{key}",
                token => new ValueTask<T>(load(token)), tags: [Tag, .. tags], cancellationToken: CancellationToken.None);
        } while (version != Version(tags));
        return value;
    }
}

internal sealed class CachedSecurityStampValidator(
    AuthorizationScopeService authorization, IOptions<IdentityOptions> identity) : ISecurityStampValidator
{
    public async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        var claims = identity.Value.ClaimsIdentity;
        var stamp = context.Principal!.FindFirst(claims.SecurityStampClaimType)?.Value;
        if (stamp is null || !Guid.TryParse(context.Principal.FindFirst(claims.UserIdClaimType)?.Value, out var id)
            || (await authorization.FindUserAsync(id, context.HttpContext.RequestAborted))?.SecurityStamp != stamp)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
        }
    }
}

// Identity may save several times inside one explicit transaction. Publish only after commit.
internal sealed class AuthCommitInterceptor(IAuthCacheInvalidator invalidator) : DbTransactionInterceptor
{
    private readonly ConditionalWeakTable<DbTransaction, HashSet<string>> _pending = new();

    internal void Track(DbTransaction transaction, HashSet<string> tags) => _pending.GetOrCreateValue(transaction).UnionWith(tags);

    public override async Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        if (_pending.Remove(transaction, out var tags)) await invalidator.InvalidateAsync(tags);
    }

    public override void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData)
    {
        if (_pending.Remove(transaction, out var tags)) invalidator.InvalidateAsync(tags).AsTask().GetAwaiter().GetResult();
    }
}

internal sealed class AuditingAndConcurrencyInterceptor(AuthCommitInterceptor commits, IAuthCacheInvalidator invalidator, TimeProvider clock)
    : SaveChangesInterceptor
{
    private readonly ConditionalWeakTable<DbContext, HashSet<string>> _pending = new();

    private void Prepare(DbContext db)
    {
        _pending.Remove(db);
        foreach (var entry in db.ChangeTracker.Entries<IVersionedEntity>().Where(e => e.State == EntityState.Modified))
        {
            entry.Entity.RowVersion = Guid.NewGuid();
            entry.Entity.UpdatedAtUtc = clock.GetUtcNow().UtcDateTime;
        }
        HashSet<string> tags = [];
        foreach (var entry in db.ChangeTracker.Entries().Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            switch (entry.Entity)
            {
                case ApplicationUser user: tags.Add(AuthCache.User(user.Id)); break;
                case IdentityUserRole<Guid> membership: tags.Add(AuthCache.User(membership.UserId)); break;
                case ApplicationRole role: tags.Add(AuthCache.Role(role.Id)); break;
                case RolePermissionGrant or RoleMenu:
                    var roleId = entry.Property(nameof(RoleMenu.RoleId));
                    tags.Add(AuthCache.Role((Guid)roleId.CurrentValue!));
                    if (roleId.IsModified) tags.Add(AuthCache.Role((Guid)roleId.OriginalValue!));
                    break;
                case MenuItem: tags.Add(AuthCache.Menus); break;
                case Department: tags.Add(AuthCache.Departments); break;
            }
        }
        if (tags.Count > 0) _pending.Add(db, tags);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
        InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Prepare(eventData.Context!);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Prepare(eventData.Context!);
        return result;
    }

    public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
        CancellationToken cancellationToken = default)
    {
        await PublishAsync(eventData.Context!);
        return result;
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        PublishAsync(eventData.Context!).AsTask().GetAwaiter().GetResult();
        return result;
    }

    private ValueTask PublishAsync(DbContext db)
    {
        if (!_pending.Remove(db, out var tags)) return ValueTask.CompletedTask;
        if (db.Database.CurrentTransaction is not { } transaction) return invalidator.InvalidateAsync(tags);
        commits.Track(transaction.GetDbTransaction(), tags);
        return ValueTask.CompletedTask;
    }
}
