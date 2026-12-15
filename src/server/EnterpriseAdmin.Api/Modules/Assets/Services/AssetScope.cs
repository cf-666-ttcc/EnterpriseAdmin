using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Assets.Entities;
using EnterpriseAdmin.Api.Modules.Permissions;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Assets.Services;

internal static class AssetScope
{
    public static IQueryable<AssetItem> Query(
        AppDbContext db,
        Guid currentUserId,
        EffectiveDataScope scope,
        bool trackChanges = false) =>
        Apply(trackChanges ? db.Assets : db.Assets.AsNoTracking(), currentUserId, scope);

    public static IQueryable<AssetItem> Apply(
        IQueryable<AssetItem> query,
        Guid currentUserId,
        EffectiveDataScope scope) =>
        query.ApplyDataScope(currentUserId, scope, a => a.OwnerUserId, a => a.DepartmentId);
}
