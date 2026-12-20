using EnterpriseAdmin.Api.Modules.Assets.Services;
using System.Security.Claims;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules;
using EnterpriseAdmin.Api.Modules.Assets;
using EnterpriseAdmin.Api.Modules.Assets.Controllers;
using EnterpriseAdmin.Api.Modules.Assets.Dtos;
using EnterpriseAdmin.Api.Modules.Assets.Entities;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.UnitTests;

public sealed class AssetsModuleTests
{
    private static AppDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"AssetsModule_{Guid.NewGuid()}")
            .Options;
        return new AppDbContext(options);
    }

    private static AssetsController CreateController(AppDbContext db, Guid userId)
    {
        var controller = new AssetsController(new AssetService(db, new AuthorizationScopeService(db), new AuditWriter(db), new EfDepartmentDirectoryReader(db)));
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId.ToString())], "Test");
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(identity),
                TraceIdentifier = "test-trace-assets"
            }
        };
        return controller;
    }

    [Fact]
    public void AssetsModule_IsDisabledInProductionMenuByDefault()
    {
        Assert.Contains(ModuleCatalog.All, m => m.Key == "assets");
        Assert.DoesNotContain(ModuleCatalog.ProductionDefaultMenus, m => m.Code == "menu.assets");
        Assert.DoesNotContain(ModuleCatalog.ProductionDefaultMenus, m => m.Code.StartsWith("btn.assets.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AssetsApi_CrossDepartmentReadAllowed_ButCrossDepartmentWriteReturns404_MissingPerm403_Concurrency409()
    {
        await using var db = CreateDb();
        var utcNow = new DateTime(2026, 12, 14, 0, 0, 0, DateTimeKind.Utc);

        // Two departments: Dept A and Dept B
        var deptA = new Department { Id = Guid.NewGuid(), Code = "DEPT-A", Name = "研发部", SortOrder = 1, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var deptB = new Department { Id = Guid.NewGuid(), Code = "DEPT-B", Name = "市场部", SortOrder = 2, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        db.Departments.AddRange(deptA, deptB);

        // Role 1: Cross-dept read (Company) + Own-dept manage (Department)
        var mgrARole = new ApplicationRole { Id = Guid.NewGuid(), Name = "AssetMgrA", NormalizedName = "ASSETMGRA" };
        // Role 2: No asset permissions
        var noPermRole = new ApplicationRole { Id = Guid.NewGuid(), Name = "NoAssetPerm", NormalizedName = "NOASSETPERM" };
        db.Roles.AddRange(mgrARole, noPermRole);

        db.RolePermissionGrants.AddRange(
            new RolePermissionGrant { Id = Guid.NewGuid(), RoleId = mgrARole.Id, PermissionCode = AssetsModule.Read, ScopeType = DataScopeType.Company },
            new RolePermissionGrant { Id = Guid.NewGuid(), RoleId = mgrARole.Id, PermissionCode = AssetsModule.Manage, ScopeType = DataScopeType.Department });

        var userA = new ApplicationUser { Id = Guid.NewGuid(), UserName = "asset.a", DisplayName = "A部门资产员", DepartmentId = deptA.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var userNoPerm = new ApplicationUser { Id = Guid.NewGuid(), UserName = "noperm", DisplayName = "无权用户", DepartmentId = deptA.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        db.Users.AddRange(userA, userNoPerm);
        db.UserRoles.AddRange(
            new IdentityUserRole<Guid> { UserId = userA.Id, RoleId = mgrARole.Id },
            new IdentityUserRole<Guid> { UserId = userNoPerm.Id, RoleId = noPermRole.Id });

        // Existing asset in Dept B
        var assetB = new AssetItem
        {
            Id = Guid.NewGuid(),
            AssetCode = "AST-B-001",
            Name = "市场部投影仪",
            Category = "办公设备",
            DepartmentId = deptB.Id,
            OwnerUserId = Guid.NewGuid(),
            IsActive = true,
            RowVersion = Guid.NewGuid(),
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };
        db.Assets.Add(assetB);
        await db.SaveChangesAsync();

        // 1. Missing permission -> 403
        var noPermController = CreateController(db, userNoPerm.Id);
        var ex403 = await Assert.ThrowsAsync<ApiException>(() => noPermController.List(new AssetListFilters(), default));
        Assert.Equal(StatusCodes.Status403Forbidden, ex403.StatusCode);

        // 2. User A can READ Dept B asset (assets.read = Company)
        var mgrAController = CreateController(db, userA.Id);
        var getB = await mgrAController.GetById(assetB.Id, CancellationToken.None);
        var okB = Assert.IsType<OkObjectResult>(getB.Result);
        var dtoB = Assert.IsType<AssetDetailDto>(okB.Value);
        Assert.Equal("AST-B-001", dtoB.AssetCode);

        // 3. User A CANNOT UPDATE or DEACTIVATE Dept B asset (assets.manage = Department) -> 404
        var exUpdateB = await Assert.ThrowsAsync<ApiException>(() =>
            mgrAController.Update(assetB.Id, new UpdateAssetRequest("篡改名称", "办公设备", null, assetB.RowVersion.ToString()), CancellationToken.None));
        Assert.Equal(StatusCodes.Status404NotFound, exUpdateB.StatusCode);

        var exDeactivateB = await Assert.ThrowsAsync<ApiException>(() =>
            mgrAController.Deactivate(assetB.Id, new DeactivateAssetRequest(assetB.RowVersion.ToString(), "跨部门停用"), CancellationToken.None));
        Assert.Equal(StatusCodes.Status404NotFound, exDeactivateB.StatusCode);

        // 4. User A can CREATE, UPDATE, and DEACTIVATE in own Dept A; stale RowVersion -> 409
        var createdResult = await mgrAController.Create(
            new CreateAssetRequest("AST-A-001", "研发部测试机", "IT设备", deptA.Id, "初始入库"),
            CancellationToken.None);
        var createdObj = Assert.IsType<CreatedAtActionResult>(createdResult.Result);
        var assetA = Assert.IsType<AssetDetailDto>(createdObj.Value);

        var staleVersion = assetA.RowVersion;
        var updatedResult = await mgrAController.Update(
            assetA.Id,
            new UpdateAssetRequest("研发部测试机-升级", "IT设备", "内存扩容", assetA.RowVersion),
            CancellationToken.None);
        var updatedObj = Assert.IsType<OkObjectResult>(updatedResult.Result);
        var assetAUpdated = Assert.IsType<AssetDetailDto>(updatedObj.Value);
        Assert.NotEqual(staleVersion, assetAUpdated.RowVersion);

        // Concurrent update with stale RowVersion -> 409
        var ex409 = await Assert.ThrowsAsync<ApiException>(() =>
            mgrAController.Update(assetA.Id, new UpdateAssetRequest("并发覆盖", "IT设备", null, staleVersion), CancellationToken.None));
        Assert.Equal(StatusCodes.Status409Conflict, ex409.StatusCode);

        // Deactivate succeeds and writes transactional audit events
        var deactivatedResult = await mgrAController.Deactivate(
            assetA.Id,
            new DeactivateAssetRequest(assetAUpdated.RowVersion, "报废"),
            CancellationToken.None);
        var deactivatedObj = Assert.IsType<OkObjectResult>(deactivatedResult.Result);
        var assetADeactivated = Assert.IsType<AssetDetailDto>(deactivatedObj.Value);
        Assert.False(assetADeactivated.IsActive);

        var audits = await db.AuditEvents.Where(a => a.ResourceType == "Asset").Select(a => a.Action).ToListAsync();
        Assert.Contains("asset.created", audits);
        Assert.Contains("asset.updated", audits);
        Assert.Contains("asset.deactivated", audits);

        // Cross-dept delete -> 404
        var exDeleteB = await Assert.ThrowsAsync<ApiException>(() =>
            mgrAController.Delete(assetB.Id, assetB.RowVersion.ToString(), CancellationToken.None));
        Assert.Equal(StatusCodes.Status404NotFound, exDeleteB.StatusCode);

        // Stale RowVersion delete -> 409
        var exDeleteStale = await Assert.ThrowsAsync<ApiException>(() =>
            mgrAController.Delete(assetA.Id, assetAUpdated.RowVersion, CancellationToken.None));
        Assert.Equal(StatusCodes.Status409Conflict, exDeleteStale.StatusCode);

        // Valid soft delete -> 204, hidden from default queries, visible via IgnoreQueryFilters(["SoftDelete"])
        var deleteResult = await mgrAController.Delete(assetA.Id, assetADeactivated.RowVersion, CancellationToken.None);
        Assert.IsType<NoContentResult>(deleteResult);

        var listAfterDelete = await mgrAController.List(new AssetListFilters(), default);
        var okList = Assert.IsType<OkObjectResult>(listAfterDelete.Result);
        var paged = Assert.IsType<EnterpriseAdmin.Api.Common.Models.PagedResult<AssetSummaryDto>>(okList.Value);
        Assert.DoesNotContain(paged.Items, i => i.Id == assetA.Id);

        var getAfterDelete = await Assert.ThrowsAsync<ApiException>(() =>
            mgrAController.GetById(assetA.Id, CancellationToken.None));
        Assert.Equal(StatusCodes.Status404NotFound, getAfterDelete.StatusCode);

        var storedDeleted = await db.Assets.IgnoreQueryFilters([QueryFilterNames.SoftDelete])
            .SingleAsync(a => a.Id == assetA.Id);
        Assert.True(storedDeleted.IsDeleted);
        Assert.Equal(userA.Id, storedDeleted.DeletedByUserId);
        Assert.NotNull(storedDeleted.DeletedAtUtc);
        Assert.Contains("asset.deleted", await db.AuditEvents.Where(a => a.ResourceType == "Asset").Select(a => a.Action).ToListAsync());
    }
}
