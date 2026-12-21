using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Audit.Application;
using EnterpriseAdmin.Api.Modules.Audit.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EnterpriseAdmin.Api.Modules.Audit.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/logs/exceptions")]
[Authorize]
[ModuleOwner("audit")]
public sealed class ExceptionLogsController(StructuredLogQueries queries) : ControllerBase
{
    [HttpGet]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<PagedResult<ExceptionLogDto>>> List(
        [FromQuery] ExceptionLogListFilters filters,
        CancellationToken ct) =>
        Ok(await queries.ListExceptionsAsync(new ExceptionLogListQuery(User.GetRequiredUserId(), filters), ct));

    [HttpGet("summary")]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<ExceptionLogSummaryDto>> GetSummary(CancellationToken ct) =>
        Ok(await queries.GetExceptionSummaryAsync(User.GetRequiredUserId(), ct));

    [HttpGet("{id:guid}")]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<ExceptionLogDto>> GetById(Guid id, CancellationToken ct) =>
        Ok(await queries.GetExceptionByIdAsync(new ExceptionLogDetailQuery(User.GetRequiredUserId(), id), ct));
}

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/logs/diffs")]
[Authorize]
[ModuleOwner("audit")]
public sealed class DiffLogsController(StructuredLogQueries queries) : ControllerBase
{
    [HttpGet]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<PagedResult<DataDiffLogDto>>> List(
        [FromQuery] DataDiffLogListFilters filters,
        CancellationToken ct) =>
        Ok(await queries.ListDiffsAsync(new DataDiffLogListQuery(User.GetRequiredUserId(), filters), ct));

    [HttpGet("{id:guid}")]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<DataDiffLogDto>> GetById(Guid id, CancellationToken ct) =>
        Ok(await queries.GetDiffByIdAsync(new DataDiffLogDetailQuery(User.GetRequiredUserId(), id), ct));
}

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/logs/requests")]
[Authorize]
[ModuleOwner("audit")]
public sealed class RequestLogsController(StructuredLogQueries queries) : ControllerBase
{
    [HttpGet]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<PagedResult<RequestLogDto>>> List(
        [FromQuery] RequestLogListFilters filters,
        CancellationToken ct) =>
        Ok(await queries.ListRequestsAsync(new RequestLogListQuery(User.GetRequiredUserId(), filters), ct));

    [HttpGet("summary")]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<RequestLogSummaryDto>> GetSummary(CancellationToken ct) =>
        Ok(await queries.GetRequestSummaryAsync(User.GetRequiredUserId(), ct));
}

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/logs/messages")]
[Authorize]
[ModuleOwner("audit")]
public sealed class MessageLogsController(StructuredLogQueries queries) : ControllerBase
{
    [HttpGet]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<PagedResult<MessageLogDto>>> List(
        [FromQuery] MessageLogListFilters filters,
        CancellationToken ct) =>
        Ok(await queries.ListMessagesAsync(new MessageLogListQuery(User.GetRequiredUserId(), filters), ct));

    [HttpGet("summary")]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<MessageLogSummaryDto>> GetSummary(CancellationToken ct) =>
        Ok(await queries.GetMessageSummaryAsync(User.GetRequiredUserId(), ct));
}

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/logs/events")]
[Authorize]
[ModuleOwner("audit")]
public sealed class EventLogsController(StructuredLogQueries queries) : ControllerBase
{
    [HttpGet]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<PagedResult<EventLogDto>>> List(
        [FromQuery] EventLogListFilters filters,
        CancellationToken ct) =>
        Ok(await queries.ListEventsAsync(new EventLogListQuery(User.GetRequiredUserId(), filters), ct));

    [HttpGet("summary")]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<EventLogSummaryDto>> GetSummary(CancellationToken ct) =>
        Ok(await queries.GetEventSummaryAsync(User.GetRequiredUserId(), ct));
}

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/logs/files")]
[Authorize]
[ModuleOwner("audit")]
public sealed class FileLogsController(StructuredLogQueries queries) : ControllerBase
{
    [HttpGet]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<PagedResult<FileLogDto>>> List(
        [FromQuery] FileLogListFilters filters,
        CancellationToken ct) =>
        Ok(await queries.ListFilesAsync(new FileLogListQuery(User.GetRequiredUserId(), filters), ct));

    [HttpGet("summary")]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<FileLogSummaryDto>> GetSummary(CancellationToken ct) =>
        Ok(await queries.GetFileSummaryAsync(User.GetRequiredUserId(), ct));
}

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/logs/trace")]
[Authorize]
[ModuleOwner("audit")]
public sealed class TraceLogsController(StructuredLogQueries queries) : ControllerBase
{
    [HttpGet("{traceId}")]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<TraceTimelineDto>> GetByTraceId(string traceId, CancellationToken ct) =>
        Ok(await queries.GetTraceTimelineAsync(new TraceTimelineQuery(User.GetRequiredUserId(), traceId), ct));
}
