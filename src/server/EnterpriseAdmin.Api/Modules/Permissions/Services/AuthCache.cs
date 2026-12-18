using System.Data.Common;
using System.Runtime.CompilerServices;
using EnterpriseAdmin.Api.Common.Caching;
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

public sealed class AuthCache(
    HybridCache cache,
    ICacheTelemetryTracker? telemetry = null,
    IOptions<CacheOptions>? cacheOptions = null) : IAuthCacheInvalidator, IAuthCacheDiagnostics
{
    public const string UsersRegionKey = "auth.users";
    public const string RolesRegionKey = "auth.roles";
    public const string DepartmentsRegionKey = "auth.departments";
    public const string MenusRegionKey = "auth.menus";
    public const string ModulesRegionKey = "auth.modules";

    internal const string Tag = "authorization";
    internal const string Departments = "auth:departments";
    internal const string Menus = "auth:menus";
    internal static string User(Guid id) => $"auth:user:{id:N}";
    internal static string Role(Guid id) => $"auth:role:{id:N}";

    private readonly Lock _gate = new();
    private readonly Dictionary<string, long> _versions = new(StringComparer.Ordinal);
    private long _generation;
    private long _reset;
    internal long Generation => Volatile.Read(ref _generation);

    public AuthCacheDiagnosticsSnapshot GetDiagnostics()
    {
        lock (_gate)
        {
            return new AuthCacheDiagnosticsSnapshot(_generation, _versions.Count);
        }
    }

    public ValueTask InvalidateAsync() => InvalidateCoreAsync(new HashSet<string> { Tag }, recordAutoTelemetry: true);

    public ValueTask InvalidateAsync(IReadOnlySet<string> tags) => InvalidateCoreAsync(tags, recordAutoTelemetry: true);

    internal ValueTask InvalidateManuallyAsync(IReadOnlySet<string>? tags = null) =>
        InvalidateCoreAsync(tags ?? new HashSet<string> { Tag }, recordAutoTelemetry: false);

    private ValueTask InvalidateCoreAsync(IReadOnlySet<string> tags, bool recordAutoTelemetry)
    {
        bool resetAll;
        lock (_gate)
        {
            var version = ++_generation;
            // Bound change tracking independently of the number of accounts ever edited.
            if (tags.Contains(Tag) || _versions.Count + tags.Count > 16_384)
            {
                _versions.Clear();
                _reset = version;
                resetAll = true;
            }
            else
            {
                foreach (var tag in tags) _versions[tag] = version;
                resetAll = false;
            }
        }

        if (recordAutoTelemetry && telemetry is not null)
        {
            RecordAutoEvictionTelemetry(tags, resetAll);
        }

        return resetAll ? cache.RemoveByTagAsync(Tag) : cache.RemoveByTagAsync(tags);
    }

    private void RecordAutoEvictionTelemetry(IReadOnlySet<string> tags, bool resetAll)
    {
        if (resetAll)
        {
            telemetry!.RecordAutoEviction(UsersRegionKey);
            telemetry.RecordAutoEviction(RolesRegionKey);
            telemetry.RecordAutoEviction(DepartmentsRegionKey);
            telemetry.RecordAutoEviction(MenusRegionKey);
            telemetry.RecordAutoEviction(ModulesRegionKey);
            return;
        }

        HashSet<string> affectedRegions = [];
        foreach (var tag in tags)
        {
            if (tag.StartsWith("auth:user:", StringComparison.Ordinal)) affectedRegions.Add(UsersRegionKey);
            else if (tag.StartsWith("auth:role:", StringComparison.Ordinal)) affectedRegions.Add(RolesRegionKey);
            else if (tag == Departments) affectedRegions.Add(DepartmentsRegionKey);
            else if (tag == Menus) affectedRegions.Add(MenusRegionKey);
            else if (tag == "auth:modules") affectedRegions.Add(ModulesRegionKey);
        }

        foreach (var region in affectedRegions)
        {
            telemetry!.RecordAutoEviction(region);
        }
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

    internal async Task<T> ReadAsync<T>(
        string key,
        string[] tags,
        Func<CancellationToken, Task<T>> load,
        CancellationToken ct,
        string? regionKey = null)
    {
        var resolvedRegion = regionKey ?? InferRegionKey(key);
        var ttl = cacheOptions?.Value.ResolveExpiration(resolvedRegion) ?? TimeSpan.FromMinutes(5);
        var entryOptions = new HybridCacheEntryOptions
        {
            LocalCacheExpiration = ttl,
            Flags = HybridCacheEntryFlags.DisableDistributedCache
        };

        long version;
        T value;
        do
        {
            version = Version(tags);
            ct.ThrowIfCancellationRequested();
            var missed = false;
            // An in-flight read can populate only its pre-commit key. Keep its DbContext alive until it finishes.
            value = await cache.GetOrCreateAsync<T>(
                $"auth:{version}:{key}",
                async token =>
                {
                    missed = true;
                    return await load(token);
                },
                entryOptions,
                tags: [Tag, .. tags],
                cancellationToken: CancellationToken.None);
            telemetry?.RecordAccess(resolvedRegion, hit: !missed);
        } while (version != Version(tags));
        return value;
    }

    private static string InferRegionKey(string key)
    {
        if (key.StartsWith("auth:user:", StringComparison.Ordinal)) return UsersRegionKey;
        if (key.StartsWith("grants:", StringComparison.Ordinal) || key.StartsWith("roles:", StringComparison.Ordinal)) return RolesRegionKey;
        if (key == "departments") return DepartmentsRegionKey;
        if (key == "menus") return MenusRegionKey;
        if (key.StartsWith("module-states:", StringComparison.Ordinal)) return ModulesRegionKey;
        return UsersRegionKey;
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
