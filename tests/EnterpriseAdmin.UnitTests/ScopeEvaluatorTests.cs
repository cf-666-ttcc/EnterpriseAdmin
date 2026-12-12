using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Modules.Organization.Domain;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;

namespace EnterpriseAdmin.UnitTests;

public sealed class ScopeEvaluatorTests
{
    private static readonly Guid HqId = Guid.NewGuid();
    private static readonly Guid DeptA = Guid.NewGuid();
    private static readonly Guid DeptAChild = Guid.NewGuid();
    private static readonly Guid DeptB = Guid.NewGuid();

    private static readonly IReadOnlyCollection<DepartmentLink> Tree =
    [
        new(HqId, null),
        new(DeptA, HqId),
        new(DeptAChild, DeptA),
        new(DeptB, HqId)
    ];

    [Fact]
    public void DeptAManager_CanAccessDeptA_CannotAccessDeptB()
    {
        var mgrA = Guid.NewGuid();
        var empA = Guid.NewGuid();
        var empB = Guid.NewGuid();
        var grants = new[]
        {
            new GrantRule(PermissionCatalog.ExpensesRead, DataScopeType.Department, false),
            new GrantRule(PermissionCatalog.ExpensesApprove, DataScopeType.Department, false)
        };

        var readScope = ScopeEvaluator.EvaluateForOperation(PermissionCatalog.ExpensesRead, DeptA, grants, Tree);
        var approveScope = ScopeEvaluator.EvaluateForOperation(PermissionCatalog.ExpensesApprove, DeptA, grants, Tree);

        Assert.True(readScope.CanAccess(mgrA, empA, DeptA));
        Assert.False(readScope.CanAccess(mgrA, empB, DeptB));
        Assert.True(approveScope.CanAccess(mgrA, empA, DeptA));
        Assert.False(approveScope.CanAccess(mgrA, empB, DeptB));
    }

    [Fact]
    public void CompanyRead_Plus_DepartmentApprove_DoesNotWidenApproveToDeptB()
    {
        var user = Guid.NewGuid();
        var empB = Guid.NewGuid();
        var grants = new[]
        {
            new GrantRule(PermissionCatalog.ExpensesRead, DataScopeType.Company, false),
            new GrantRule(PermissionCatalog.ExpensesApprove, DataScopeType.Department, false)
        };

        var readScope = ScopeEvaluator.EvaluateForOperation(PermissionCatalog.ExpensesRead, DeptA, grants, Tree);
        var approveScope = ScopeEvaluator.EvaluateForOperation(PermissionCatalog.ExpensesApprove, DeptA, grants, Tree);

        Assert.True(readScope.CanAccess(user, empB, DeptB));
        Assert.False(approveScope.CanAccess(user, empB, DeptB));
    }

    [Fact]
    public void SystemAdmin_HasNoExpensePermissions()
    {
        var adminGrants = new[]
        {
            new GrantRule(PermissionCatalog.UsersManage, DataScopeType.Company, false),
            new GrantRule(PermissionCatalog.RolesManage, DataScopeType.Company, false)
        };

        var readScope = ScopeEvaluator.EvaluateForOperation(PermissionCatalog.ExpensesRead, HqId, adminGrants, Tree);
        var approveScope = ScopeEvaluator.EvaluateForOperation(PermissionCatalog.ExpensesApprove, HqId, adminGrants, Tree);

        Assert.False(readScope.HasPermission);
        Assert.False(approveScope.HasPermission);
    }

    [Fact]
    public void IncludeSubDepartments_ExplicitOptionControlsChildVisibility()
    {
        var user = Guid.NewGuid();
        var empChild = Guid.NewGuid();

        var withoutChildren = ScopeEvaluator.EvaluateForOperation(
            PermissionCatalog.ExpensesRead,
            DeptA,
            [new GrantRule(PermissionCatalog.ExpensesRead, DataScopeType.Department, IncludeSubDepartments: false)],
            Tree);

        var withChildren = ScopeEvaluator.EvaluateForOperation(
            PermissionCatalog.ExpensesRead,
            DeptA,
            [new GrantRule(PermissionCatalog.ExpensesRead, DataScopeType.Department, IncludeSubDepartments: true)],
            Tree);

        Assert.False(withoutChildren.CanAccess(user, empChild, DeptAChild));
        Assert.True(withChildren.CanAccess(user, empChild, DeptAChild));
    }

    [Fact]
    public void DepartmentHierarchyValidator_DetectsSelfAndIndirectCycles()
    {
        var parents = new Dictionary<Guid, Guid?>
        {
            [HqId] = null,
            [DeptA] = HqId,
            [DeptAChild] = DeptA
        };

        var selfEx = Assert.Throws<ApiException>(() =>
            DepartmentHierarchyValidator.EnsureNoCycle(DeptA, DeptA, parents));
        Assert.Equal("DEPARTMENT_CYCLE_DETECTED", selfEx.Code);

        var cycleEx = Assert.Throws<ApiException>(() =>
            DepartmentHierarchyValidator.EnsureNoCycle(DeptA, DeptAChild, parents));
        Assert.Equal("DEPARTMENT_CYCLE_DETECTED", cycleEx.Code);
    }
}
