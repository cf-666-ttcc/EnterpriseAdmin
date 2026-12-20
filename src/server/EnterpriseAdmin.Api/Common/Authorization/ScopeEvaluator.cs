using System.Text.Json;
using EnterpriseAdmin.Api.Common.Authorization;

namespace EnterpriseAdmin.Api.Common.Authorization;

/// <summary>
/// Pure, deterministic evaluator for permission + per-operation data scope rules.
/// Guarantees that a wider scope on one operation (e.g. expenses.read = Company)
/// NEVER widens another operation (e.g. expenses.approve = Department).
/// </summary>
public static class ScopeEvaluator
{
    public static IReadOnlyDictionary<Guid, List<Guid>> BuildChildrenLookup(
        IReadOnlyCollection<DepartmentLink> allDepartments)
    {
        var lookup = new Dictionary<Guid, List<Guid>>();
        foreach (var dept in allDepartments)
        {
            if (!dept.ParentId.HasValue)
            {
                continue;
            }

            if (!lookup.TryGetValue(dept.ParentId.Value, out var list))
            {
                list = [];
                lookup[dept.ParentId.Value] = list;
            }
            list.Add(dept.Id);
        }
        return lookup;
    }

    public static EffectiveDataScope EvaluateForOperation(
        string permissionCode,
        Guid? userDepartmentId,
        IEnumerable<GrantRule> userGrants,
        IReadOnlyCollection<DepartmentLink> allDepartments,
        IReadOnlyDictionary<Guid, List<Guid>>? prebuiltChildrenLookup = null)
    {
        var matchingGrants = userGrants
            .Where(g => string.Equals(g.PermissionCode, permissionCode, StringComparison.Ordinal))
            .ToList();

        if (matchingGrants.Count == 0)
        {
            return EffectiveDataScope.Denied;
        }

        // Fast-path: Company scope dominates everything
        if (matchingGrants.Any(g => g.ScopeType == DataScopeType.Company))
        {
            return new EffectiveDataScope(true, true, false, new HashSet<Guid>());
        }

        var includeSelf = false;
        var allowedDepts = new HashSet<Guid>();
        IReadOnlyDictionary<Guid, List<Guid>>? childrenLookup = prebuiltChildrenLookup;

        foreach (var grant in matchingGrants)
        {
            switch (grant.ScopeType)
            {
                case DataScopeType.Self:
                    includeSelf = true;
                    break;

                case DataScopeType.Department:
                    if (userDepartmentId.HasValue)
                    {
                        if (grant.IncludeSubDepartments && childrenLookup is null)
                        {
                            childrenLookup = BuildChildrenLookup(allDepartments);
                        }
                        AddDepartmentWithOptionalChildren(
                            userDepartmentId.Value,
                            grant.IncludeSubDepartments,
                            childrenLookup,
                            allowedDepts);
                    }
                    break;

                case DataScopeType.SpecificDepartments:
                    if (grant.SpecificDepartmentIds is { Count: > 0 })
                    {
                        if (grant.IncludeSubDepartments && childrenLookup is null)
                        {
                            childrenLookup = BuildChildrenLookup(allDepartments);
                        }
                        foreach (var deptId in grant.SpecificDepartmentIds)
                        {
                            AddDepartmentWithOptionalChildren(
                                deptId,
                                grant.IncludeSubDepartments,
                                childrenLookup,
                                allowedDepts);
                        }
                    }
                    break;
            }
        }

        return new EffectiveDataScope(true, false, includeSelf, allowedDepts);
    }

    /// <summary>
    /// Computes the exact intersection of two effective scopes (e.g., expenses.read ∩ expenses.export).
    /// Prevents post-transfer cross-department leakage by tracking SelfRestrictedDepartmentIds.
    /// </summary>
    public static EffectiveDataScope Intersect(
        EffectiveDataScope left,
        EffectiveDataScope right,
        Guid? userDepartmentId)
    {
        if (!left.HasPermission || !right.HasPermission)
        {
            return EffectiveDataScope.Denied;
        }

        if (left.IsCompanyWide)
        {
            return right;
        }

        if (right.IsCompanyWide)
        {
            return left;
        }

        var intersectedDepts = new HashSet<Guid>(left.AllowedDepartmentIds);
        intersectedDepts.IntersectWith(right.AllowedDepartmentIds);

        // Exact boolean algebra for (Dept in L_D || (Self && Dept in L_S)) && (Dept in R_D || (Self && Dept in R_S)):
        // Unrestricted Self only holds if BOTH sides allow unrestricted Self.
        var leftUnrestrictedSelf = left.IncludeSelf && left.SelfRestrictedDepartmentIds is null;
        var rightUnrestrictedSelf = right.IncludeSelf && right.SelfRestrictedDepartmentIds is null;

        if (leftUnrestrictedSelf && rightUnrestrictedSelf)
        {
            return new EffectiveDataScope(true, false, true, intersectedDepts, null);
        }

        // Otherwise, any remaining self-access is restricted to departments allowed by the non-unrestricted side(s).
        var selfDepts = new HashSet<Guid>();

        if (left.IncludeSelf)
        {
            // (Self && Dept in L_S) && (Dept in R_D || (Self && Dept in R_S))
            if (left.SelfRestrictedDepartmentIds is null)
            {
                selfDepts.UnionWith(right.AllowedDepartmentIds);
                if (right.IncludeSelf && right.SelfRestrictedDepartmentIds is not null)
                {
                    selfDepts.UnionWith(right.SelfRestrictedDepartmentIds);
                }
            }
            else
            {
                foreach (var d in left.SelfRestrictedDepartmentIds)
                {
                    if (right.AllowedDepartmentIds.Contains(d)
                        || (right.IncludeSelf && (right.SelfRestrictedDepartmentIds is null || right.SelfRestrictedDepartmentIds.Contains(d))))
                    {
                        selfDepts.Add(d);
                    }
                }
            }
        }

        if (right.IncludeSelf)
        {
            // (Dept in L_D || (Self && Dept in L_S)) && (Self && Dept in R_S)
            if (right.SelfRestrictedDepartmentIds is null)
            {
                selfDepts.UnionWith(left.AllowedDepartmentIds);
                if (left.IncludeSelf && left.SelfRestrictedDepartmentIds is not null)
                {
                    selfDepts.UnionWith(left.SelfRestrictedDepartmentIds);
                }
            }
            else
            {
                foreach (var d in right.SelfRestrictedDepartmentIds)
                {
                    if (left.AllowedDepartmentIds.Contains(d)
                        || (left.IncludeSelf && (left.SelfRestrictedDepartmentIds is null || left.SelfRestrictedDepartmentIds.Contains(d))))
                    {
                        selfDepts.Add(d);
                    }
                }
            }
        }

        // Remove departments already unconditionally covered by intersectedDepts
        selfDepts.ExceptWith(intersectedDepts);

        var includeSelf = selfDepts.Count > 0;
        return new EffectiveDataScope(
            true,
            false,
            includeSelf,
            intersectedDepts,
            includeSelf ? selfDepts : null);
    }

    public static IReadOnlyCollection<Guid> ParseSpecificDepartmentIds(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Array.Empty<Guid>();
        }

        try
        {
            return JsonSerializer.Deserialize<List<Guid>>(json) ?? [];
        }
        catch (JsonException)
        {
            return Array.Empty<Guid>();
        }
    }

    private static void AddDepartmentWithOptionalChildren(
        Guid rootDepartmentId,
        bool includeSubDepartments,
        IReadOnlyDictionary<Guid, List<Guid>>? childrenLookup,
        HashSet<Guid> target)
    {
        target.Add(rootDepartmentId);
        if (!includeSubDepartments || childrenLookup is null)
        {
            return;
        }

        var queue = new Queue<Guid>();
        queue.Enqueue(rootDepartmentId);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!childrenLookup.TryGetValue(current, out var children))
            {
                continue;
            }

            foreach (var childId in children)
            {
                if (target.Add(childId))
                {
                    queue.Enqueue(childId);
                }
            }
        }
    }
}
