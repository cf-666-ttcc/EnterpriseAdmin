using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Modules.Organization.Entities;

namespace EnterpriseAdmin.Api.Modules.Organization.Domain;

public static class DepartmentHierarchyValidator
{
    /// <summary>
    /// Validates that assigning newParentId to departmentId does not create a self-parent or cycle.
    /// </summary>
    public static void EnsureNoCycle(
        Guid departmentId,
        Guid? newParentId,
        IReadOnlyDictionary<Guid, Guid?> parentLookup)
    {
        if (!newParentId.HasValue)
        {
            return;
        }

        if (newParentId.Value == departmentId)
        {
            throw ApiException.BadRequest("DEPARTMENT_CYCLE_DETECTED", "部门不能将自身设为上级部门");
        }

        var visited = new HashSet<Guid> { departmentId };
        Guid? cursor = newParentId;
        while (cursor.HasValue)
        {
            if (!visited.Add(cursor.Value))
            {
                throw ApiException.BadRequest("DEPARTMENT_CYCLE_DETECTED", "部门层级存在循环引用");
            }

            parentLookup.TryGetValue(cursor.Value, out cursor);
        }
    }
}
