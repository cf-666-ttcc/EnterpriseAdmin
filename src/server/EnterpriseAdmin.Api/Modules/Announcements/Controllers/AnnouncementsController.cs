using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Announcements.Dtos;
using EnterpriseAdmin.Api.Modules.Announcements.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EnterpriseAdmin.Api.Modules.Announcements.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}")]
[Authorize]
[ModuleOwner(AnnouncementsModule.ModuleKey)]
public sealed class AnnouncementsController(AnnouncementService service, AnnouncementQueries queries) : ControllerBase
{
    [HttpGet("announcements")]
    [RequirePermission(AnnouncementsModule.Manage, AnnouncementsModule.Publish, AnnouncementsModule.Withdraw, AnnouncementsModule.Receipts)]
    public Task<PagedResult<AnnouncementSummary>> List([FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        queries.ListAsync(User.GetRequiredUserId(), page, pageSize, ct);

    [HttpGet("announcements/{id:guid}")]
    [RequirePermission(AnnouncementsModule.Manage)]
    public Task<AnnouncementDto> Detail(Guid id, CancellationToken ct) =>
        queries.DetailAsync(User.GetRequiredUserId(), id, ct);

    [HttpPost("announcements")]
    [RequirePermission(AnnouncementsModule.Manage)]
    [ProducesResponseType<AnnouncementDto>(StatusCodes.Status201Created)]
    public async Task<ActionResult<AnnouncementDto>> Create(Draft input, CancellationToken ct)
    {
        var item = await service.SaveAsync(User.GetRequiredUserId(), null, input, HttpContext.TraceIdentifier, ct);
        return CreatedAtAction(nameof(Detail), new { id = item.Id }, item);
    }

    [HttpPatch("announcements/{id:guid}")]
    [RequirePermission(AnnouncementsModule.Manage)]
    public Task<AnnouncementDto> Edit(Guid id, Draft input, CancellationToken ct) =>
        service.SaveAsync(User.GetRequiredUserId(), id, input, HttpContext.TraceIdentifier, ct);

    [HttpPost("announcements/{id:guid}/preview")]
    [RequirePermission(AnnouncementsModule.Publish)]
    public Task<AudiencePreview> Preview(Guid id, CancellationToken ct) =>
        service.PreviewAsync(User.GetRequiredUserId(), id, ct);

    [HttpPost("announcements/{id:guid}/publish")]
    [RequirePermission(AnnouncementsModule.Publish)]
    [ProducesResponseType<EnqueuedJobResponse>(StatusCodes.Status202Accepted)]
    public async Task<ActionResult<EnqueuedJobResponse>> Publish(Guid id, PublishInput input, CancellationToken ct)
    {
        var job = await service.PublishAsync(User.GetRequiredUserId(), id, input, HttpContext.TraceIdentifier, ct);
        var response = EnqueuedJobResponse.For(job);
        return Accepted(response.StatusUrl, response);
    }

    [HttpPost("announcements/{id:guid}/schedule")]
    [RequirePermission(AnnouncementsModule.Publish)]
    public Task<AnnouncementSummary> Schedule(Guid id, [FromBody] ScheduleAnnouncementInput input, CancellationToken ct) =>
        service.ScheduleAsync(User.GetRequiredUserId(), id, input, HttpContext.TraceIdentifier, ct);

    [HttpPost("announcements/{id:guid}/cancel-schedule")]
    [RequirePermission(AnnouncementsModule.Publish, AnnouncementsModule.Withdraw)]
    public Task<AnnouncementSummary> CancelSchedule(Guid id, [FromQuery] Guid versionId, CancellationToken ct) =>
        service.CancelScheduleAsync(User.GetRequiredUserId(), id, versionId, HttpContext.TraceIdentifier, ct);

    [HttpPost("announcements/{id:guid}/withdraw")]
    [RequirePermission(AnnouncementsModule.Withdraw)]
    public async Task<IActionResult> Withdraw(Guid id, [FromQuery] Guid versionId, CancellationToken ct)
    {
        await service.WithdrawAsync(User.GetRequiredUserId(), id, versionId, HttpContext.TraceIdentifier, ct);
        return NoContent();
    }

    [HttpGet("announcements/{id:guid}/receipts")]
    [RequirePermission(AnnouncementsModule.Receipts)]
    public Task<ReceiptReport> Receipts(Guid id, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        queries.ReceiptsAsync(User.GetRequiredUserId(), id, page, pageSize, ct);

    [HttpGet("me/announcements/recent")]
    public Task<List<RecentAnnouncementDto>> Recent([FromQuery] int? limit, CancellationToken ct) =>
        queries.RecentAsync(User.GetRequiredUserId(), limit, ct);

    [HttpGet("me/announcements/{id:guid}")]
    public Task<PersonalAnnouncement> Open(Guid id, CancellationToken ct) =>
        service.OpenAsync(User.GetRequiredUserId(), id, ct);

    [HttpPost("me/announcements/{id:guid}/acknowledge")]
    public Task<DateTime> Acknowledge(Guid id, [FromQuery] Guid versionId, CancellationToken ct) =>
        service.AcknowledgeAsync(User.GetRequiredUserId(), id, versionId, HttpContext.TraceIdentifier, ct);

    [HttpGet("me/announcements/{id:guid}/files/{fileId:guid}")]
    public async Task<IActionResult> Download(Guid id, Guid fileId, CancellationToken ct)
    {
        var (stream, file) = await service.AttachmentAsync(User.GetRequiredUserId(), id, fileId, ct);
        Response.Headers.CacheControl = "no-store, private";
        return File(stream, file.ContentType, file.OriginalFileName);
    }
}
