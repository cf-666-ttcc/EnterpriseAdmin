using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Modules.Expenses;
using EnterpriseAdmin.Api.Modules.Jobs.Configuration;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Organization.Services;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Dtos;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.System.Domain;

namespace EnterpriseAdmin.UnitTests;

public sealed class BatchBUnitTests
{
    [Fact]
    public void LastSystemAdminProtection_Throws409_WhenOnlyOneActiveAdminRemains()
    {
        var adminId = Guid.NewGuid();
        var ex = Assert.Throws<ApiException>(() =>
            UserIdentityPolicy.EnsureNotLastActiveAdmin(new LastActiveAdminCheck(adminId, [adminId])));

        Assert.Equal(409, ex.StatusCode);
        Assert.Equal("LAST_SYSTEM_ADMIN_PROTECTED", ex.Code);
    }

    [Fact]
    public void LastSystemAdminProtection_AllowsDisable_WhenAnotherActiveAdminExists()
    {
        var admin1 = Guid.NewGuid();
        var admin2 = Guid.NewGuid();
        UserIdentityPolicy.EnsureNotLastActiveAdmin(new LastActiveAdminCheck(admin1, [admin1, admin2]));
    }

    [Fact]
    public void RoleDelegation_NonSysAdminCannotGrantSystemAdminRole()
    {
        var ex = Assert.Throws<ApiException>(() =>
            UserIdentityPolicy.EnsureCanDelegateRoles(new UserRoleDelegationCheck(["DeptManager"], ["SystemAdmin"])));

        Assert.Equal(403, ex.StatusCode);
        Assert.Equal("ROLE_DELEGATION_FORBIDDEN", ex.Code);
    }

    [Fact]
    public void RoleGrantValidation_RejectsUnregisteredPermissionCode()
    {
        var ex = Assert.Throws<ApiException>(() =>
            RoleGrantService.ValidateGrantInputs([new RoleGrantInput("fake.permission", "Company")]));

        Assert.Equal(400, ex.StatusCode);
        Assert.Equal("INVALID_PERMISSION_CODE", ex.Code);
    }

    [Theory]
    [InlineData("=CMD|' /C calc'!A0", "'=CMD|' /C calc'!A0")]
    [InlineData("+1+1", "'+1+1")]
    [InlineData("-2+3", "'-2+3")]
    [InlineData("@SUM(A1:A2)", "'@SUM(A1:A2)")]
    [InlineData("hello, world", "\"hello, world\"")]
    public void CsvSecurityHelper_NeutralizesFormulaInjectionAndEscapesCommas(string input, string expected)
    {
        Assert.Equal(expected, CsvSecurityHelper.EscapeCell(input));
    }

    [Fact]
    public void ExportScopeIntersection_NarrowsCompanyReadToDepartmentExport()
    {
        var deptA = Guid.NewGuid();
        var deptB = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var empA = Guid.NewGuid();
        var empB = Guid.NewGuid();
        var tree = new DepartmentLink[] { new(deptA, null), new(deptB, null) };

        var grants = new[]
        {
            new GrantRule(ExpensesModule.Read, DataScopeType.Company, false),
            new GrantRule(ExpensesModule.Export, DataScopeType.Department, false)
        };

        var readScope = ScopeEvaluator.EvaluateForOperation(ExpensesModule.Read, deptA, grants, tree);
        var exportScope = ScopeEvaluator.EvaluateForOperation(ExpensesModule.Export, deptA, grants, tree);
        var effective = ScopeEvaluator.Intersect(readScope, exportScope, deptA);

        Assert.True(effective.HasPermission);
        Assert.True(effective.CanAccess(userId, empA, deptA));
        Assert.False(effective.CanAccess(userId, empB, deptB));
    }

    [Fact]
    public void SystemSettingValidator_AllowsWhitelistedAndRejectsSensitiveOrOutOfRange()
    {
        var validator = new SystemSettingValidator([new ExportsOptions().RetentionSetting()]);
        Assert.Equal("15", validator.Validate(ExportsOptions.RetentionKey, "15"));

        var outOfRange = Assert.Throws<ApiException>(() =>
            validator.Validate(ExportsOptions.RetentionKey, "99"));
        Assert.Equal(400, outOfRange.StatusCode);

        var secretKey = Assert.Throws<ApiException>(() =>
            validator.Validate("SmtpPassword", "secret123"));
        Assert.Equal(400, secretKey.StatusCode);
        Assert.Equal("SETTING_KEY_NOT_ALLOWED", secretKey.Code);
    }
}
