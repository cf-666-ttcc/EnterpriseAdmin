using System.Diagnostics;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Logging.Infrastructure.Queries;
using EnterpriseAdmin.Api.Modules.Logging.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace EnterpriseAdmin.Api.Modules.Logging.Api;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/logging")]
[Authorize]
[ModuleOwner("logging")]
[Tags("Logging")]
public sealed class LoggingController(
    LogQueries queries,
    LogCorrelationService correlationService,
    ILogExportEnqueuer? exportEnqueuer = null) : ControllerBase
{
    [HttpGet("access")]
    [RequirePermission(LoggingModule.Read)]
    public Task<PagedResult<AccessLogDto>> ListAccessLogs(
        [FromQuery] AccessLogListRequest request, CancellationToken ct) =>
        queries.ListAccessLogsAsync(User.GetRequiredUserId(), request, ct);

    [HttpGet("operations")]
    [RequirePermission(LoggingModule.Read)]
    public Task<PagedResult<OperationLogDto>> ListOperationLogs(
        [FromQuery] OperationLogListRequest request, CancellationToken ct) =>
        queries.ListOperationLogsAsync(User.GetRequiredUserId(), request, ct);

    [HttpPost("operations/export")]
    [RequirePermission(LoggingModule.Export)]
    [EnableRateLimiting("export")]
    [ProducesResponseType<LogExportJobAcceptedDto>(StatusCodes.Status202Accepted)]
    public async Task<ActionResult<LogExportJobAcceptedDto>> ExportOperationLogs(
        [FromBody] OperationLogExportRequest request, CancellationToken ct)
    {
        if (exportEnqueuer is null)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
        var traceId = Activity.Current?.TraceId.ToString() ?? HttpContext.TraceIdentifier;
        var jobId = await exportEnqueuer.EnqueueOperationsExportAsync(
            User.GetRequiredUserId(),
            new OperationLogExportFilters(
                request.Action, request.ModuleKey, request.TraceId, request.ActorId,
                request.ActorName, request.ResourceType, request.ResourceId,
                request.Outcome, request.ClientIp, request.FromUtc, request.ToUtc),
            traceId,
            ct);
        return Accepted(new LogExportJobAcceptedDto(jobId));
    }

    [HttpGet("auth")]
    [RequirePermission(LoggingModule.Read)]
    public Task<PagedResult<AuthLogDto>> ListAuthLogs(
        [FromQuery] AuthLogListRequest request, CancellationToken ct) =>
        queries.ListAuthLogsAsync(User.GetRequiredUserId(), request, ct);

    [HttpGet("exceptions")]
    [RequirePermission(LoggingModule.Read)]
    public Task<PagedResult<ExceptionLogDto>> ListExceptionLogs(
        [FromQuery] ExceptionLogListRequest request, CancellationToken ct) =>
        queries.ListExceptionLogsAsync(User.GetRequiredUserId(), request, ct);

    [HttpGet("data-changes")]
    [RequirePermission(LoggingModule.Read)]
    public Task<PagedResult<DataChangeLogDto>> ListDataChangeLogs(
        [FromQuery] DataChangeLogListRequest request, CancellationToken ct) =>
        queries.ListDataChangeLogsAsync(User.GetRequiredUserId(), request, ct);

    [HttpGet("field-changes")]
    [RequirePermission(LoggingModule.Read)]
    public Task<PagedResult<FieldChangeLogDto>> ListFieldChangeLogs(
        [FromQuery] FieldChangeLogListRequest request, CancellationToken ct) =>
        queries.ListFieldChangeLogsAsync(User.GetRequiredUserId(), request, ct);

    [HttpGet("permission-changes")]
    [RequirePermission(LoggingModule.Read)]
    public Task<PagedResult<PermissionChangeLogDto>> ListPermissionChangeLogs(
        [FromQuery] PermissionChangeLogListRequest request, CancellationToken ct) =>
        queries.ListPermissionChangeLogsAsync(User.GetRequiredUserId(), request, ct);

    [HttpGet("policy-hits")]
    [RequirePermission(LoggingModule.Read)]
    public Task<PagedResult<PolicyHitLogDto>> ListPolicyHitLogs(
        [FromQuery] PolicyHitLogListRequest request, CancellationToken ct) =>
        queries.ListPolicyHitLogsAsync(User.GetRequiredUserId(), request, ct);

    [HttpGet("outbound-http")]
    [RequirePermission(LoggingModule.Read)]
    public Task<PagedResult<OutboundHttpLogDto>> ListOutboundHttpLogs(
        [FromQuery] OutboundHttpLogListRequest request, CancellationToken ct) =>
        queries.ListOutboundHttpLogsAsync(User.GetRequiredUserId(), request, ct);

    [HttpGet("system-events")]
    [RequirePermission(LoggingModule.Read)]
    public Task<PagedResult<SystemEventLogDto>> ListSystemEventLogs(
        [FromQuery] SystemEventLogListRequest request, CancellationToken ct) =>
        queries.ListSystemEventLogsAsync(User.GetRequiredUserId(), request, ct);

    [HttpGet("correlate")]
    [RequirePermission(LoggingModule.Read)]
    public Task<LogCorrelationResultDto> Correlate(
        [FromQuery] LogCorrelationRequest request, CancellationToken ct) =>
        correlationService.CorrelateAsync(User.GetRequiredUserId(), request, ct);
}
