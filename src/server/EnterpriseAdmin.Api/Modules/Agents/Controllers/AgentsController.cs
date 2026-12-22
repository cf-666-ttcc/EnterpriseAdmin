using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Agents.Dtos;
using EnterpriseAdmin.Api.Modules.Agents.Services;
using EnterpriseAdmin.Api.Modules.Monitoring;
using FileSignatures;
using FileSignatures.Formats;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace EnterpriseAdmin.Api.Modules.Agents.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/agents")]
[Authorize]
[ModuleOwner(AgentsModule.ModuleKey)]
public sealed partial class AgentsController(
    AgentRuntimeService runtimeService,
    AgentUsageService usageService,
    AgentAlertDiagnosisService diagnosisService,
    AgentBackgroundRunManager backgroundRunManager,
    ILogger<AgentsController> logger) : ControllerBase
{
    private static readonly JsonSerializerOptions SseJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly FileFormatInspector ImageFormatInspector = new([new Png(), new Jpeg()]);
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private const int MaxAttachmentCount = 2;
    private const long MaxImageBytes = 2 * 1024 * 1024;
    private const long MaxTextLogBytes = 256 * 1024;
    private const int MaxTextLogChars = 24000;

    [HttpGet("catalog")]
    [RequirePermission(AgentsModule.Chat)]
    [ProducesResponseType(typeof(AgentCatalogResponseDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AgentCatalogResponseDto>> GetCatalog(CancellationToken ct) =>
        Ok(await runtimeService.GetCatalogAsync(User.GetRequiredUserId(), HttpContext.TraceIdentifier, ct));

    [HttpGet("usage")]
    [RequirePermission(AgentsModule.Chat)]
    [ProducesResponseType(typeof(AgentUsageSummaryDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AgentUsageSummaryDto>> GetUsage(
        [FromQuery] int days = 7,
        [FromQuery] string? scope = "mine",
        CancellationToken ct = default) =>
        Ok(await usageService.GetUsageSummaryAsync(User.GetRequiredUserId(), days, scope, ct));

    [HttpGet("alert-diagnoses/{alertId:guid}")]
    [RequirePermission(MonitoringModule.Read)]
    [ProducesResponseType(typeof(IReadOnlyList<AgentAlertDiagnosisDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AgentAlertDiagnosisDto>>> GetAlertDiagnoses(
        Guid alertId,
        CancellationToken ct) =>
        Ok(await diagnosisService.ListForAlertAsync(User.GetRequiredUserId(), alertId, ct));

    [HttpPost("alert-diagnoses/{alertId:guid}/trigger")]
    [RequirePermission(AgentsModule.Chat)]
    [EnableRateLimiting("agent")]
    [ProducesResponseType(typeof(TriggerAlertDiagnosisResponseDto), StatusCodes.Status202Accepted)]
    public async Task<ActionResult<TriggerAlertDiagnosisResponseDto>> TriggerAlertDiagnosis(
        Guid alertId,
        CancellationToken ct)
    {
        var result = await diagnosisService.TriggerManualAsync(
            User.GetRequiredUserId(),
            alertId,
            HttpContext.TraceIdentifier,
            ct);
        return Accepted($"/api/v1/agents/alert-diagnoses/{alertId:D}", result);
    }

    [HttpGet("sessions")]
    [RequirePermission(AgentsModule.Chat)]
    [ProducesResponseType(typeof(IReadOnlyList<AgentSessionSummaryDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AgentSessionSummaryDto>>> ListSessions(CancellationToken ct) =>
        Ok(await runtimeService.ListSessionsAsync(User.GetRequiredUserId(), ct));

    [HttpPost("sessions")]
    [RequirePermission(AgentsModule.Chat)]
    [ProducesResponseType(typeof(AgentSessionDetailDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<AgentSessionDetailDto>> CreateSession(
        [FromBody] CreateAgentSessionRequest? request,
        CancellationToken ct)
    {
        var created = await runtimeService.CreateSessionAsync(
            User.GetRequiredUserId(),
            request ?? new CreateAgentSessionRequest(),
            HttpContext.TraceIdentifier,
            ct);
        return Created($"/api/v1/agents/sessions/{created.Id:D}", created);
    }

    [HttpGet("sessions/{id:guid}")]
    [RequirePermission(AgentsModule.Chat)]
    [ProducesResponseType(typeof(AgentSessionDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AgentSessionDetailDto>> GetSession(Guid id, CancellationToken ct) =>
        Ok(await runtimeService.GetSessionDetailAsync(User.GetRequiredUserId(), id, ct));

    [HttpGet("sessions/{id:guid}/messages")]
    [RequirePermission(AgentsModule.Chat)]
    [ProducesResponseType(typeof(AgentSessionMessagesPageDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AgentSessionMessagesPageDto>> GetSessionMessages(
        Guid id,
        [FromQuery] Guid? beforeMessageId = null,
        [FromQuery] int limit = AgentRuntimeService.DefaultSessionMessagePageSize,
        CancellationToken ct = default) =>
        Ok(await runtimeService.GetSessionMessagesPageAsync(User.GetRequiredUserId(), id, beforeMessageId, limit, ct));

    [HttpPatch("sessions/{id:guid}/active-branch")]
    [RequirePermission(AgentsModule.Chat)]
    [ProducesResponseType(typeof(AgentSessionDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AgentSessionDetailDto>> SwitchActiveBranch(
        Guid id,
        [FromBody] SwitchAgentBranchRequest request,
        CancellationToken ct) =>
        Ok(await runtimeService.SwitchActiveBranchAsync(
            User.GetRequiredUserId(),
            id,
            request,
            HttpContext.TraceIdentifier,
            ct));

    [HttpPut("sessions/{id:guid}/messages/{messageId:guid}/feedback")]
    [RequirePermission(AgentsModule.Chat)]
    [ProducesResponseType(typeof(AgentMessageFeedbackDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AgentMessageFeedbackDto>> SubmitMessageFeedback(
        Guid id,
        Guid messageId,
        [FromBody] SubmitAgentMessageFeedbackRequest request,
        CancellationToken ct) =>
        Ok(await runtimeService.SubmitMessageFeedbackAsync(
            User.GetRequiredUserId(),
            id,
            messageId,
            request,
            HttpContext.TraceIdentifier,
            ct));

    [HttpDelete("sessions/{id:guid}/messages/{messageId:guid}/feedback")]
    [RequirePermission(AgentsModule.Chat)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> DeleteMessageFeedback(
        Guid id,
        Guid messageId,
        CancellationToken ct)
    {
        await runtimeService.DeleteMessageFeedbackAsync(
            User.GetRequiredUserId(),
            id,
            messageId,
            HttpContext.TraceIdentifier,
            ct);
        return NoContent();
    }

    [HttpPost("sessions/{id:guid}/messages/{messageId:guid}/reload-runs")]
    [RequirePermission(AgentsModule.Chat)]
    [EnableRateLimiting("agent")]
    [ProducesResponseType(typeof(AgentBackgroundRunDto), StatusCodes.Status202Accepted)]
    public async Task<ActionResult<AgentBackgroundRunDto>> StartReloadRun(
        Guid id,
        Guid messageId,
        [FromBody] ReloadAgentMessageRequest? request,
        CancellationToken ct)
    {
        var run = await backgroundRunManager.StartChatReloadRunAsync(
            User.GetRequiredUserId(),
            id,
            messageId,
            request ?? new ReloadAgentMessageRequest(),
            HttpContext.TraceIdentifier,
            ct);
        return Accepted($"/api/v1/agents/runs/{run.Id:D}", run);
    }

    [HttpPost("sessions/{id:guid}/messages/{messageId:guid}/edit-runs")]
    [RequirePermission(AgentsModule.Chat)]
    [EnableRateLimiting("agent")]
    [ProducesResponseType(typeof(AgentBackgroundRunDto), StatusCodes.Status202Accepted)]
    public async Task<ActionResult<AgentBackgroundRunDto>> StartEditRun(
        Guid id,
        Guid messageId,
        [FromBody] EditAgentMessageRequest request,
        CancellationToken ct)
    {
        var run = await backgroundRunManager.StartChatEditRunAsync(
            User.GetRequiredUserId(),
            id,
            messageId,
            request,
            HttpContext.TraceIdentifier,
            ct);
        return Accepted($"/api/v1/agents/runs/{run.Id:D}", run);
    }

    [HttpPatch("sessions/{id:guid}")]
    [RequirePermission(AgentsModule.Chat)]
    [ProducesResponseType(typeof(AgentSessionSummaryDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AgentSessionSummaryDto>> RenameSession(
        Guid id,
        [FromBody] RenameAgentSessionRequest request,
        CancellationToken ct) =>
        Ok(await runtimeService.RenameSessionAsync(
            User.GetRequiredUserId(),
            id,
            request,
            HttpContext.TraceIdentifier,
            ct));

    [HttpPatch("sessions/{id:guid}/model")]
    [RequirePermission(AgentsModule.Chat)]
    [ProducesResponseType(typeof(AgentSessionDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AgentSessionDetailDto>> SwitchSessionModel(
        Guid id,
        [FromBody] SwitchAgentSessionModelRequest request,
        CancellationToken ct) =>
        Ok(await runtimeService.SwitchSessionModelAsync(
            User.GetRequiredUserId(),
            id,
            request,
            HttpContext.TraceIdentifier,
            ct));

    [HttpPatch("sessions/{id:guid}/mode")]
    [RequirePermission(AgentsModule.Chat)]
    [ProducesResponseType(typeof(AgentSessionDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AgentSessionDetailDto>> SwitchSessionMode(
        Guid id,
        [FromBody] SwitchAgentSessionModeRequest request,
        CancellationToken ct) =>
        Ok(await runtimeService.SwitchSessionModeAsync(
            User.GetRequiredUserId(),
            id,
            request,
            HttpContext.TraceIdentifier,
            ct));

    [HttpDelete("sessions/{id:guid}")]
    [RequirePermission(AgentsModule.Chat)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> DeleteSession(Guid id, CancellationToken ct)
    {
        await runtimeService.DeleteSessionAsync(User.GetRequiredUserId(), id, HttpContext.TraceIdentifier, ct);
        return NoContent();
    }

    [HttpPost("sessions/{id:guid}/messages/stream")]
    [RequirePermission(AgentsModule.Chat)]
    [EnableRateLimiting("agent")]
    [DisableRequestTimeout]
    [Produces("text/event-stream")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task StreamMessage(
        Guid id,
        [FromBody] SendAgentMessageRequest request,
        CancellationToken ct)
    {
        // Validate ownership, permissions, version, and LLM readiness BEFORE flushing SSE headers
        // so errors cleanly return standard application/problem+json via GlobalExceptionHandler.
        var prepared = await runtimeService.PrepareMessageRunAsync(User.GetRequiredUserId(), id, request, ct);
        await WriteSseStreamAsync(prepared, ct);
    }

    [HttpPost("sessions/{id:guid}/messages/stream-with-attachments")]
    [RequirePermission(AgentsModule.Chat)]
    [EnableRateLimiting("agent")]
    [DisableRequestTimeout]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    [Produces("text/event-stream")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task StreamMessageWithAttachments(
        Guid id,
        [FromForm] string message,
        [FromForm] string? rowVersion,
        [FromForm] List<IFormFile>? files,
        [FromForm] string? reasoningEffort = null,
        [FromForm] string? pageContextJson = null,
        [FromForm] string? agentMode = null,
        CancellationToken ct = default)
    {
        AgentPageContextDto? pageContext = null;
        if (!string.IsNullOrWhiteSpace(pageContextJson))
        {
            try
            {
                pageContext = JsonSerializer.Deserialize<AgentPageContextDto>(pageContextJson, SseJsonOptions);
            }
            catch (JsonException)
            {
                throw ApiException.BadRequest("VALIDATION_ERROR", "页面上下文 JSON 格式无效");
            }
        }

        var attachments = await ReadAndValidateAttachmentsAsync(files, ct);
        var prepared = await runtimeService.PrepareMessageRunWithAttachmentsAsync(
            User.GetRequiredUserId(),
            id,
            new SendAgentMessageRequest(message, rowVersion, reasoningEffort, pageContext, agentMode),
            attachments,
            ct);
        await WriteSseStreamAsync(prepared, ct);
    }

    private static async Task<List<AgentRuntimeService.AgentAttachmentInput>> ReadAndValidateAttachmentsAsync(
        List<IFormFile>? files,
        CancellationToken ct)
    {
        if (files is null || files.Count == 0)
        {
            return [];
        }

        if (files.Count > MaxAttachmentCount)
        {
            throw ApiException.BadRequest("AGENT_ATTACHMENT_LIMIT", $"单次最多上传 {MaxAttachmentCount} 个附件");
        }

        var result = new List<AgentRuntimeService.AgentAttachmentInput>(files.Count);
        foreach (var file in files)
        {
            var safeName = Path.GetFileName(file.FileName);
            var ext = Path.GetExtension(safeName).ToLowerInvariant();
            if (file.Length <= 0)
            {
                throw ApiException.BadRequest("AGENT_ATTACHMENT_INVALID", $"附件 '{safeName}' 不能为空");
            }

            if (ext is ".png" or ".jpg" or ".jpeg")
            {
                if (file.Length > MaxImageBytes)
                {
                    throw new ApiException(StatusCodes.Status413PayloadTooLarge, "AGENT_ATTACHMENT_TOO_LARGE", $"图片附件 '{safeName}' 超过 2MB 上限");
                }

                await using var ms = new MemoryStream();
                await file.CopyToAsync(ms, ct);
                var bytes = ms.ToArray();
                ms.Position = 0;

                var detected = ImageFormatInspector.DetermineFileFormat(ms);
                var valid = (ext == ".png" && detected is Png) || (ext is ".jpg" or ".jpeg" && detected is Jpeg);
                if (!valid)
                {
                    throw ApiException.BadRequest("AGENT_ATTACHMENT_INVALID", $"图片附件 '{safeName}' 文件签名校验失败");
                }

                var mime = ext == ".png" ? "image/png" : "image/jpeg";
                var hash = Convert.ToHexString(SHA256.HashData(bytes))[..12].ToLowerInvariant();
                result.Add(new AgentRuntimeService.AgentAttachmentInput(safeName, mime, bytes.LongLength, "image", hash, bytes, null));
            }
            else if (ext is ".txt" or ".log" or ".json")
            {
                if (file.Length > MaxTextLogBytes)
                {
                    throw new ApiException(StatusCodes.Status413PayloadTooLarge, "AGENT_ATTACHMENT_TOO_LARGE", $"文本附件 '{safeName}' 超过 256KB 上限");
                }

                await using var ms = new MemoryStream();
                await file.CopyToAsync(ms, ct);
                var bytes = ms.ToArray();

                string decoded;
                try
                {
                    decoded = StrictUtf8.GetString(bytes);
                }
                catch (DecoderFallbackException)
                {
                    throw ApiException.BadRequest("AGENT_ATTACHMENT_INVALID", $"文本附件 '{safeName}' 不是有效的 UTF-8 文本");
                }

                if (decoded.Length > MaxTextLogChars)
                {
                    decoded = $"{decoded[..MaxTextLogChars]}\n... [truncated]";
                }

                var mime = ext == ".json" ? "application/json; charset=utf-8" : "text/plain; charset=utf-8";
                var hash = Convert.ToHexString(SHA256.HashData(bytes))[..12].ToLowerInvariant();
                result.Add(new AgentRuntimeService.AgentAttachmentInput(safeName, mime, bytes.LongLength, "text", hash, bytes, decoded));
            }
            else
            {
                throw ApiException.BadRequest("AGENT_ATTACHMENT_TYPE_NOT_ALLOWED", $"不支持的附件类型：{ext}（仅支持 .png/.jpg/.jpeg/.txt/.log/.json）");
            }
        }

        return result;
    }

    [HttpGet("sessions/{id:guid}/attachments/{fileId:guid}")]
    [RequirePermission(AgentsModule.Chat)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetSessionAttachment(
        Guid id,
        Guid fileId,
        [FromQuery] bool download = false,
        CancellationToken ct = default)
    {
        var attachment = await runtimeService.OpenSessionAttachmentAsync(User.GetRequiredUserId(), id, fileId, ct);
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
        Response.Headers.CacheControl = download ? "no-store, private" : "private, max-age=300";

        return download
            ? File(attachment.Stream, attachment.ContentType, attachment.FileName)
            : File(attachment.Stream, attachment.ContentType);
    }

    [HttpPost("sessions/{id:guid}/approvals/stream")]
    [RequirePermission(AgentsModule.Chat)]
    [EnableRateLimiting("agent")]
    [DisableRequestTimeout]
    [Produces("text/event-stream")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task StreamApproval(
        Guid id,
        [FromBody] SubmitAgentApprovalRequest request,
        CancellationToken ct)
    {
        var prepared = await runtimeService.PrepareApprovalRunAsync(User.GetRequiredUserId(), id, request, ct);
        await WriteSseStreamAsync(prepared, ct);
    }

    // ──────────────────────────────────────────────────────────────
    // Detached Background Runs & Resumable SSE Stream Reconnection
    // ──────────────────────────────────────────────────────────────

    [HttpPost("sessions/{id:guid}/runs")]
    [RequirePermission(AgentsModule.Chat)]
    [EnableRateLimiting("agent")]
    [ProducesResponseType(typeof(AgentBackgroundRunDto), StatusCodes.Status202Accepted)]
    public async Task<ActionResult<AgentBackgroundRunDto>> StartSessionRun(
        Guid id,
        [FromBody] SendAgentMessageRequest request,
        CancellationToken ct)
    {
        var run = await backgroundRunManager.StartChatMessageRunAsync(
            User.GetRequiredUserId(),
            id,
            request,
            [],
            HttpContext.TraceIdentifier,
            ct);
        return Accepted($"/api/v1/agents/runs/{run.Id:D}", run);
    }

    [HttpPost("sessions/{id:guid}/runs-with-attachments")]
    [RequirePermission(AgentsModule.Chat)]
    [EnableRateLimiting("agent")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    [ProducesResponseType(typeof(AgentBackgroundRunDto), StatusCodes.Status202Accepted)]
    public async Task<ActionResult<AgentBackgroundRunDto>> StartSessionRunWithAttachments(
        Guid id,
        [FromForm] string message,
        [FromForm] string? rowVersion,
        [FromForm] List<IFormFile>? files,
        [FromForm] string? reasoningEffort = null,
        [FromForm] string? pageContextJson = null,
        [FromForm] string? agentMode = null,
        CancellationToken ct = default)
    {
        AgentPageContextDto? pageContext = null;
        if (!string.IsNullOrWhiteSpace(pageContextJson))
        {
            try
            {
                pageContext = JsonSerializer.Deserialize<AgentPageContextDto>(pageContextJson, SseJsonOptions);
            }
            catch (JsonException)
            {
                throw ApiException.BadRequest("VALIDATION_ERROR", "页面上下文 JSON 格式无效");
            }
        }

        var attachments = await ReadAndValidateAttachmentsAsync(files, ct);
        var run = await backgroundRunManager.StartChatMessageRunAsync(
            User.GetRequiredUserId(),
            id,
            new SendAgentMessageRequest(message, rowVersion, reasoningEffort, pageContext, agentMode),
            attachments,
            HttpContext.TraceIdentifier,
            ct);
        return Accepted($"/api/v1/agents/runs/{run.Id:D}", run);
    }

    [HttpPost("sessions/{id:guid}/approvals/runs")]
    [RequirePermission(AgentsModule.Chat)]
    [EnableRateLimiting("agent")]
    [ProducesResponseType(typeof(AgentBackgroundRunDto), StatusCodes.Status202Accepted)]
    public async Task<ActionResult<AgentBackgroundRunDto>> StartApprovalRun(
        Guid id,
        [FromBody] SubmitAgentApprovalRequest request,
        CancellationToken ct)
    {
        var run = await backgroundRunManager.StartChatApprovalRunAsync(
            User.GetRequiredUserId(),
            id,
            request,
            HttpContext.TraceIdentifier,
            ct);
        return Accepted($"/api/v1/agents/runs/{run.Id:D}", run);
    }

    [HttpGet("sessions/{id:guid}/active-run")]
    [RequirePermission(AgentsModule.Chat)]
    [ProducesResponseType(typeof(AgentBackgroundRunDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<ActionResult<AgentBackgroundRunDto>> GetActiveSessionRun(Guid id, CancellationToken ct)
    {
        var active = await backgroundRunManager.GetActiveSessionRunAsync(User.GetRequiredUserId(), id, ct);
        return active is null ? NoContent() : Ok(active);
    }

    [HttpGet("runs")]
    [RequirePermission(AgentsModule.Chat)]
    [ProducesResponseType(typeof(IReadOnlyList<AgentBackgroundRunDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AgentBackgroundRunDto>>> ListRuns(
        [FromQuery] int limit = 30,
        CancellationToken ct = default) =>
        Ok(await backgroundRunManager.ListRunsAsync(User.GetRequiredUserId(), limit, ct));

    [HttpGet("runs/{runId:guid}")]
    [RequirePermission(AgentsModule.Chat)]
    [ProducesResponseType(typeof(AgentBackgroundRunDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AgentBackgroundRunDto>> GetRun(Guid runId, CancellationToken ct) =>
        Ok(await backgroundRunManager.GetRunAsync(User.GetRequiredUserId(), runId, ct));

    [HttpPost("runs/{runId:guid}/cancel")]
    [RequirePermission(AgentsModule.Chat)]
    [ProducesResponseType(typeof(AgentBackgroundRunDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AgentBackgroundRunDto>> CancelRun(Guid runId, CancellationToken ct) =>
        Ok(await backgroundRunManager.CancelRunAsync(User.GetRequiredUserId(), runId, ct));

    [HttpPost("runs/{runId:guid}/inject")]
    [RequirePermission(AgentsModule.Chat)]
    [EnableRateLimiting("agent")]
    [ProducesResponseType(typeof(InjectRunMessageResponseDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<InjectRunMessageResponseDto>> InjectRunMessage(
        Guid runId,
        [FromBody] InjectRunMessageRequest request,
        CancellationToken ct) =>
        Ok(await backgroundRunManager.InjectMessageAsync(User.GetRequiredUserId(), runId, request, ct));

    [HttpGet("runs/{runId:guid}/events")]
    [RequirePermission(AgentsModule.Chat)]
    [DisableRequestTimeout]
    [Produces("text/event-stream")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task StreamRunEvents(
        Guid runId,
        [FromQuery] int? afterSeq = null,
        CancellationToken ct = default)
    {
        var cursor = afterSeq ?? 0;
        if (!afterSeq.HasValue
            && Request.Headers.TryGetValue("Last-Event-ID", out var lastEventHeader)
            && int.TryParse(lastEventHeader.ToString(), out var parsedHeaderSeq))
        {
            cursor = parsedHeaderSeq;
        }

        // Validate authorization before flushing SSE headers
        await backgroundRunManager.GetRunAsync(User.GetRequiredUserId(), runId, ct);

        Response.StatusCode = StatusCodes.Status200OK;
        Response.ContentType = "text/event-stream; charset=utf-8";
        Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
        Response.Headers["X-Accel-Buffering"] = "no";
        await Response.StartAsync(ct);

        try
        {
            await foreach (var evt in backgroundRunManager.SubscribeEventsAsync(User.GetRequiredUserId(), runId, cursor, ct))
            {
                await Response.WriteAsync($"id: {evt.Seq}\nevent: {evt.EventType}\ndata: {evt.PayloadJson}\n\n", ct);
                await Response.Body.FlushAsync(ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Client disconnected — detached background run keeps running cleanly.
        }
    }

    private async Task WriteSseStreamAsync(AgentRuntimeService.PreparedAgentRun prepared, CancellationToken ct)
    {
        Response.StatusCode = StatusCodes.Status200OK;
        Response.ContentType = "text/event-stream; charset=utf-8";
        Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
        Response.Headers["X-Accel-Buffering"] = "no";
        await Response.StartAsync(ct);

        try
        {
            await foreach (var evt in runtimeService.ExecutePreparedRunStreamingAsync(prepared, HttpContext.TraceIdentifier, ct))
            {
                var json = JsonSerializer.Serialize(evt.Payload, SseJsonOptions);
                await Response.WriteAsync($"event: {evt.EventType}\ndata: {json}\n\n", ct);
                await Response.Body.FlushAsync(ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Client disconnected or aborted stream — do not treat as server error.
        }
        catch (ApiException ex)
        {
            var errPayload = JsonSerializer.Serialize(new
            {
                code = ex.Code,
                message = ex.Title,
                traceId = HttpContext.TraceIdentifier
            }, SseJsonOptions);
            await Response.WriteAsync($"event: error\ndata: {errPayload}\n\n", CancellationToken.None);
            await Response.Body.FlushAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            LogStreamingFailed(logger, ex, prepared.SessionRecord.Id, HttpContext.TraceIdentifier);
            var errPayload = JsonSerializer.Serialize(new
            {
                code = "AGENT_UPSTREAM_ERROR",
                message = "模型服务调用失败，请检查模型配置或稍后重试",
                traceId = HttpContext.TraceIdentifier
            }, SseJsonOptions);
            await Response.WriteAsync($"event: error\ndata: {errPayload}\n\n", CancellationToken.None);
            await Response.Body.FlushAsync(CancellationToken.None);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Agent streaming failed for session {SessionId} (TraceId: {TraceId})")]
    private static partial void LogStreamingFailed(ILogger logger, Exception ex, Guid sessionId, string traceId);
}
