using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Jobs.Dtos;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Transfers.Dtos;
using EnterpriseAdmin.Api.Modules.Transfers.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EnterpriseAdmin.Api.Modules.Transfers.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}")]
[Authorize]
[ModuleOwner("transfers")]
public sealed class TransfersController(PositionTransfers service) : ControllerBase
{
    [HttpGet("transfers/positions/template")]
    [RequirePermission(TransfersModule.PositionsImport)]
    public async Task<IActionResult> Template(CancellationToken ct)
    {
        await service.AccessAsync(new TransferAccessQuery(User.GetRequiredUserId(), Export: false), ct);
        return File(CsvSecurityHelper.BuildUtf8Csv([PositionCsv.Header, "001,平台维护员,DEPT-A,20"]),
            "text/csv; charset=utf-8", $"{PositionCsv.Version}.csv");
    }

    [HttpPost("imports/preview")]
    [RequirePermission(TransfersModule.PositionsImport)]
    public Task<ImportPreview> Preview(ImportRequest input, CancellationToken ct) =>
        service.PreviewAsync(new PreviewPositionImportCommand(
            User.GetRequiredUserId(), input, HttpContext.TraceIdentifier), ct);

    [HttpGet("imports/{id:guid}")]
    [RequirePermission(TransfersModule.PositionsImport)]
    public Task<ImportPreview> Get(Guid id, CancellationToken ct) =>
        service.GetAsync(new PositionBatchQuery(User.GetRequiredUserId(), id), ct);

    [HttpPost("imports/{id:guid}/confirm")]
    [RequirePermission(TransfersModule.PositionsImport)]
    [ProducesResponseType<EnqueuedJobResponse>(StatusCodes.Status202Accepted)]
    public async Task<ActionResult<EnqueuedJobResponse>> Confirm(Guid id, ConfirmImport input, CancellationToken ct)
    {
        var response = EnqueuedJobResponse.For(await service.ConfirmAsync(new ConfirmPositionImportCommand(
            User.GetRequiredUserId(), id, input, HttpContext.TraceIdentifier), ct));
        return Accepted(response.StatusUrl, response);
    }

    [HttpPost("imports/{id:guid}/errors")]
    [RequirePermission(TransfersModule.PositionsImport)]
    [ProducesResponseType<EnqueuedJobResponse>(StatusCodes.Status202Accepted)]
    public async Task<ActionResult<EnqueuedJobResponse>> Errors(Guid id, CancellationToken ct)
    {
        var response = EnqueuedJobResponse.For(await service.ReportAsync(new PositionImportReportCommand(
            User.GetRequiredUserId(), id, HttpContext.TraceIdentifier), ct));
        return Accepted(response.StatusUrl, response);
    }

    [HttpPost("exports")]
    [RequirePermission(TransfersModule.PositionsExport)]
    [ProducesResponseType<EnqueuedJobResponse>(StatusCodes.Status202Accepted)]
    public async Task<ActionResult<EnqueuedJobResponse>> Export(PositionExport input, CancellationToken ct)
    {
        var response = EnqueuedJobResponse.For(await service.ExportAsync(new ExportPositionsCommand(
            User.GetRequiredUserId(), input, HttpContext.TraceIdentifier), ct));
        return Accepted(response.StatusUrl, response);
    }
}
