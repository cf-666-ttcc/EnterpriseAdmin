using System.Text.Json;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;

namespace EnterpriseAdmin.Api.Modules.Permissions;

public sealed record DepartmentLink(Guid Id, Guid? ParentId);

public sealed record GrantRule(
    string PermissionCode,
    DataScopeType ScopeType,
    bool IncludeSubDepartments,
    IReadOnlyCollection<Guid>? SpecificDepartmentIds = null);

/// <summary>
/// Effective data scope computed strictly for a single operation (or intersection of operations).
/// </summary>
public sealed record EffectiveDataScope(
    bool HasPermission,
    bool IsCompanyWide,
    bool IncludeSelf,
    IReadOnlySet<Guid> AllowedDepartmentIds)
{
    public static readonly EffectiveDataScope Denied =
        new(false, false, false, new HashSet<Guid>());

    /// <summary>
    /// Evaluates whether a department-scoped object (e.g., an ExpenseRequest) falls within this effective scope.
    /// </summary>
    public bool CanAccess(Guid currentUserId, Guid ownerUserId, Guid departmentIdSnapshot)
    {
        if (!HasPermission)
        {
            return false;
        }

        if (IsCompanyWide)
        {
            return true;
        }

        if (AllowedDepartmentIds.Contains(departmentIdSnapshot))
        {
            return true;
        }

        return IncludeSelf && ownerUserId == currentUserId;
    }
}

/// <summary>
/// Pure, deterministic evaluator for permission + per-operation data scope rules.
/// Guarantees that a wider scope on one operation (e.g. expenses.read = Company)
/// NEVER widens another operation (e.g. expenses.approve = Department).
/// </summary>
public static class ScopeEvaluator
{
    public static EffectiveDataScope EvaluateForOperation(
        string permissionCode,
        Guid? userDepartmentId,
        IEnumerable<GrantRule> userGrants,
        IReadOnlyCollection<DepartmentLink> allDepartments)
    {
        var matchingGrants = userGrants
            .Where(g => string.Equals(g.PermissionCode, permissionCode, StringComparison.Ordinal))
            .ToList();

        if (matchingGrants.Count == 0)
        {
            return EffectiveDataScope.Denied;
        }

        var isCompanyWide = false;
        var includeSelf = false;
        var allowedDepts = new HashSet<Guid>();

        foreach (var grant in matchingGrants)
        {
            switch (grant.ScopeType)
            {
                case DataScopeType.Company:
                    isCompanyWide = true;
                    break;

                case DataScopeType.Self:
                    includeSelf = true;
                    break;

                case DataScopeType.Department:
                    if (userDepartmentId.HasValue)
                    {
                        AddDepartmentWithOptionalChildren(
                            userDepartmentId.Value,
                            grant.IncludeSubDepartments,
                            allDepartments,
                            allowedDepts);
                    }
                    break;

                case DataScopeType.SpecificDepartments:
                    if (grant.SpecificDepartmentIds is not null)
                    {
                        foreach (var deptId in grant.SpecificDepartmentIds)
                        {
                            AddDepartmentWithOptionalChildren(
                                deptId,
                                grant.IncludeSubDepartments,
                                allDepartments,
                                allowedDepts);
                        }
                    }
                    break;
            }
        }

        return new EffectiveDataScope(true, isCompanyWide, includeSelf, allowedDepts);
    }

    /// <summary>
    /// Computes the intersection of two effective scopes (e.g., expenses.read ∩ expenses.export).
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

        var leftAllowsSelf = left.IncludeSelf || (userDepartmentId.HasValue && left.AllowedDepartmentIds.Contains(userDepartmentId.Value));
        var rightAllowsSelf = right.IncludeSelf || (userDepartmentId.HasValue && right.AllowedDepartmentIds.Contains(userDepartmentId.Value));
        var includeSelf = leftAllowsSelf && rightAllowsSelf;

        return new EffectiveDataScope(true, false, includeSelf, intersectedDepts);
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
        IReadOnlyCollection<DepartmentLink> allDepartments,
        HashSet<Guid> target)
    {
        target.Add(rootDepartmentId);
        if (!includeSubDepartments)
        {
            return;
        }

        var childrenLookup = allDepartments
            .Where(d => d.ParentId.HasValue)
            .GroupBy(d => d.ParentId!.Value)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Id).ToList());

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
