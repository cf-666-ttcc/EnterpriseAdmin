using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using EnterpriseAdmin.Api.Modules.Organization.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EnterpriseAdmin.Api.Modules.Organization.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/users")]
[Authorize]
[ModuleOwner("organization")]
public sealed class UsersController(
    UserQueries queries,
    UserLifecycleService lifecycle,
    UserRoleAssignmentService roleAssignments,
    UserCredentialService credentials) : ControllerBase
{
    [HttpGet]
    [RequirePermission(OrganizationModule.UsersRead)]
    public async Task<ActionResult<PagedResult<UserSummaryDto>>> List(
        [FromQuery] UserListQuery query,
        CancellationToken ct) =>
        Ok(await queries.ListAsync(query with { CurrentUserId = User.GetRequiredUserId() }, ct));

    [HttpGet("{id:guid}")]
    [RequirePermission(OrganizationModule.UsersRead)]
    public async Task<ActionResult<UserSummaryDto>> GetById(Guid id, CancellationToken ct) =>
        Ok(await queries.GetByIdAsync(new UserByIdQuery(User.GetRequiredUserId(), id), ct));

    [HttpGet("{id:guid}/assignment-history")]
    [RequirePermission(OrganizationModule.UsersRead)]
    public async Task<ActionResult<PagedResult<UserAssignmentHistoryDto>>> GetAssignmentHistory(
        Guid id,
        [FromQuery] UserAssignmentHistoryQuery query,
        CancellationToken ct) =>
        Ok(await queries.GetAssignmentHistoryAsync(
            new UserAssignmentHistoryCommand(User.GetRequiredUserId(), id, query.Page, query.PageSize), ct));

    [HttpPost]
    [RequirePermission(OrganizationModule.UsersManage)]
    public async Task<ActionResult<UserSummaryDto>> Create([FromBody] CreateUserRequest request, CancellationToken ct)
    {
        var created = await lifecycle.CreateAsync(
            new CreateUserCommand(User.GetRequiredUserId(), request, HttpContext.TraceIdentifier), ct);
        return Created($"/api/v1/users/{created.Id}", created);
    }

    [HttpPatch("{id:guid}")]
    [RequirePermission(OrganizationModule.UsersManage)]
    public async Task<ActionResult<UserSummaryDto>> Update(Guid id, [FromBody] UpdateUserRequest request, CancellationToken ct) =>
        Ok(await lifecycle.UpdateAsync(
            new UpdateUserCommand(User.GetRequiredUserId(), id, request, HttpContext.TraceIdentifier), ct));

    [HttpPost("{id:guid}/disable")]
    [RequirePermission(OrganizationModule.UsersManage)]
    public async Task<IActionResult> Disable(Guid id, CancellationToken ct)
    {
        await lifecycle.DisableAsync(
            new UserActionCommand(User.GetRequiredUserId(), id, HttpContext.TraceIdentifier), ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/enable")]
    [RequirePermission(OrganizationModule.UsersManage)]
    public async Task<IActionResult> Enable(Guid id, CancellationToken ct)
    {
        await lifecycle.EnableAsync(
            new UserActionCommand(User.GetRequiredUserId(), id, HttpContext.TraceIdentifier), ct);
        return NoContent();
    }

    [HttpPut("{id:guid}/roles")]
    [RequirePermission(OrganizationModule.UsersManage)]
    public async Task<ActionResult<UserSummaryDto>> AssignRoles(
        Guid id,
        [FromBody] AssignUserRolesRequest request,
        CancellationToken ct) =>
        Ok(await roleAssignments.AssignRolesAsync(
            new AssignUserRolesCommand(User.GetRequiredUserId(), id, request, HttpContext.TraceIdentifier), ct));

    [HttpPost("{id:guid}/reset-password")]
    [RequirePermission(OrganizationModule.UsersManage)]
    public async Task<IActionResult> ResetPassword(Guid id, [FromBody] ResetPasswordRequest request, CancellationToken ct)
    {
        await credentials.ResetPasswordAsync(new ResetUserPasswordCommand(
            User.GetRequiredUserId(), id, request, HttpContext.TraceIdentifier), ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/unlock")]
    [RequirePermission(OrganizationModule.UsersManage)]
    public async Task<IActionResult> Unlock(Guid id, CancellationToken ct)
    {
        await credentials.UnlockAsync(new UnlockUserCommand(
            User.GetRequiredUserId(), id, HttpContext.TraceIdentifier), ct);
        return NoContent();
    }
}
