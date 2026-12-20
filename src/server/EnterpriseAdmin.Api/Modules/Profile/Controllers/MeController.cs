using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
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
public sealed class MeController(ProfileService profileService) : ControllerBase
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
}
