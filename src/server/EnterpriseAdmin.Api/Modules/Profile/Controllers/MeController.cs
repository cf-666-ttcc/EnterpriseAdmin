using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Logging.Contracts;
using EnterpriseAdmin.Api.Modules.Profile.Dtos;
using EnterpriseAdmin.Api.Modules.Profile.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace EnterpriseAdmin.Api.Modules.Profile.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/me")]
[Authorize]
[ModuleOwner("profile")]
public sealed class MeController(
    ProfileService profileService,
    ILoginHistoryReader? loginHistoryReader = null) : ControllerBase
{
    [HttpGet("profile")]
    public async Task<ActionResult<UserProfileDto>> GetProfile(CancellationToken ct) =>
        Ok(await profileService.GetProfileAsync(User.GetRequiredUserId(), ct));

    [HttpPut("avatar")]
    public async Task<ActionResult<UserProfileDto>> UpdateAvatar([FromBody] UpdateAvatarRequest request, CancellationToken ct) =>
        Ok(await profileService.UpdateAvatarAsync(
            new UpdateAvatarCommand(User.GetRequiredUserId(), request, HttpContext.TraceIdentifier), ct));

    [HttpDelete("avatar")]
    public async Task<ActionResult<UserProfileDto>> DeleteAvatar([FromQuery, BindRequired] Guid rowVersion, CancellationToken ct) =>
        Ok(await profileService.DeleteAvatarAsync(
            new DeleteAvatarCommand(User.GetRequiredUserId(), rowVersion, HttpContext.TraceIdentifier), ct));

    [HttpGet("preferences")]
    public async Task<ActionResult<UserPreferencesDto>> GetPreferences(CancellationToken ct) =>
        Ok(await profileService.GetPreferencesAsync(User.GetRequiredUserId(), ct));

    [HttpPatch("preferences/{group}")]
    public async Task<ActionResult<PreferenceGroupDto>> PatchPreferences(
        string group,
        [FromBody] PatchPreferenceGroupRequest request,
        CancellationToken ct) =>
        Ok(await profileService.PatchPreferenceGroupAsync(
            new PatchPreferenceGroupCommand(User.GetRequiredUserId(), group, request), ct));

    [HttpGet("auth-history")]
    public async Task<ActionResult<PagedResult<PersonalAuthHistoryItemDto>>> ListAuthHistory(
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        CancellationToken ct)
    {
        var (p, s) = PaginationHelper.Normalize(page, pageSize);
        if (loginHistoryReader is null)
        {
            return Ok(new PagedResult<PersonalAuthHistoryItemDto>([], p, s, 0));
        }
        return Ok(await loginHistoryReader.ListMineAsync(User.GetRequiredUserId(), p, s, ct));
    }
}
