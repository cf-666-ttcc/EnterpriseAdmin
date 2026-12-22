using System.Text;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Agents.Dtos;
using EnterpriseAdmin.Api.Modules.Agents.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace EnterpriseAdmin.Api.Modules.Agents.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/agents/knowledge")]
[Authorize]
[ModuleOwner(AgentsModule.ModuleKey)]
public sealed class AgentKnowledgeController(AgentKnowledgeService knowledgeService) : ControllerBase
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly HashSet<string> AllowedUploadExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".md",
        ".txt",
        ".json",
        ".log"
    };

    [HttpGet("status")]
    [RequirePermission(AgentsModule.Chat)]
    [ProducesResponseType(typeof(AgentVectorStoreStatusDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AgentVectorStoreStatusDto>> GetStatus(
        [FromQuery] bool refresh = false,
        CancellationToken ct = default) =>
        Ok(await knowledgeService.GetStatusAsync(User.GetRequiredUserId(), refresh, ct));

    [HttpGet("collections")]
    [RequirePermission(AgentsModule.Chat)]
    [ProducesResponseType(typeof(IReadOnlyList<AgentKnowledgeCollectionDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AgentKnowledgeCollectionDto>>> ListCollections(CancellationToken ct) =>
        Ok(await knowledgeService.ListCollectionsAsync(User.GetRequiredUserId(), ct));

    [HttpPost("collections")]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(AgentKnowledgeCollectionDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<AgentKnowledgeCollectionDto>> CreateCollection(
        [FromBody] CreateAgentKnowledgeCollectionRequest request,
        CancellationToken ct)
    {
        var created = await knowledgeService.CreateCollectionAsync(
            User.GetRequiredUserId(),
            request,
            HttpContext.TraceIdentifier,
            ct);
        return Created($"/api/v1/agents/knowledge/collections/{created.Id:D}", created);
    }

    [HttpPut("collections/{id:guid}")]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(AgentKnowledgeCollectionDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AgentKnowledgeCollectionDto>> UpdateCollection(
        Guid id,
        [FromBody] UpdateAgentKnowledgeCollectionRequest request,
        CancellationToken ct) =>
        Ok(await knowledgeService.UpdateCollectionAsync(
            User.GetRequiredUserId(),
            id,
            request,
            HttpContext.TraceIdentifier,
            ct));

    [HttpDelete("collections/{id:guid}")]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> DeleteCollection(Guid id, CancellationToken ct)
    {
        await knowledgeService.DeleteCollectionAsync(User.GetRequiredUserId(), id, HttpContext.TraceIdentifier, ct);
        return NoContent();
    }

    [HttpGet("collections/{collectionId:guid}/documents")]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(IReadOnlyList<AgentKnowledgeDocumentDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AgentKnowledgeDocumentDto>>> ListDocuments(
        Guid collectionId,
        CancellationToken ct) =>
        Ok(await knowledgeService.ListDocumentsAsync(User.GetRequiredUserId(), collectionId, ct));

    [HttpPost("collections/{collectionId:guid}/documents")]
    [RequirePermission(AgentsModule.Manage)]
    [EnableRateLimiting("agent")]
    [ProducesResponseType(typeof(AgentKnowledgeDocumentDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<AgentKnowledgeDocumentDto>> IngestDocument(
        Guid collectionId,
        [FromBody] IngestAgentKnowledgeDocumentRequest request,
        CancellationToken ct)
    {
        var created = await knowledgeService.IngestDocumentAsync(
            User.GetRequiredUserId(),
            collectionId,
            request,
            HttpContext.TraceIdentifier,
            ct);
        return Created($"/api/v1/agents/knowledge/documents/{created.Id:D}", created);
    }

    [HttpPost("collections/{collectionId:guid}/documents/upload")]
    [RequirePermission(AgentsModule.Manage)]
    [EnableRateLimiting("agent")]
    [RequestSizeLimit(2 * 1024 * 1024)]
    [ProducesResponseType(typeof(AgentKnowledgeDocumentDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<AgentKnowledgeDocumentDto>> UploadDocument(
        Guid collectionId,
        IFormFile file,
        [FromForm] string? title = null,
        CancellationToken ct = default)
    {
        if (file is null || file.Length == 0)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "请选择要上传的知识文档文件");
        }

        if (file.Length > 2 * 1024 * 1024)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "单个知识库文本文件大小不能超过 2 MB");
        }

        var ext = Path.GetExtension(file.FileName);
        if (string.IsNullOrWhiteSpace(ext) || !AllowedUploadExtensions.Contains(ext))
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "仅支持上传 .md、.txt、.json 或 .log 文本文件");
        }

        string content;
        try
        {
            await using var stream = file.OpenReadStream();
            using var reader = new StreamReader(stream, StrictUtf8, detectEncodingFromByteOrderMarks: false);
            content = await reader.ReadToEndAsync(ct);
        }
        catch (DecoderFallbackException)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "上传的知识文档不是合法的 UTF-8 文本文件");
        }

        if (content.StartsWith('\uFEFF'))
        {
            content = content[1..];
        }

        if (content.Contains('\0'))
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "上传的知识文档包含二进制控制字节，仅允许纯文本文件");
        }

        var resolvedTitle = string.IsNullOrWhiteSpace(title)
            ? Path.GetFileNameWithoutExtension(file.FileName)
            : title.Trim();

        var created = await knowledgeService.IngestDocumentAsync(
            User.GetRequiredUserId(),
            collectionId,
            new IngestAgentKnowledgeDocumentRequest(
                Title: string.IsNullOrWhiteSpace(resolvedTitle) ? file.FileName : resolvedTitle,
                Content: content,
                SourceType: "Upload",
                SourceUri: $"upload:{file.FileName}"),
            HttpContext.TraceIdentifier,
            ct);

        return Created($"/api/v1/agents/knowledge/documents/{created.Id:D}", created);
    }

    [HttpGet("documents/{documentId:guid}/chunks")]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(IReadOnlyList<AgentKnowledgeChunkDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AgentKnowledgeChunkDto>>> ListChunks(
        Guid documentId,
        CancellationToken ct) =>
        Ok(await knowledgeService.ListDocumentChunksAsync(User.GetRequiredUserId(), documentId, ct));

    [HttpDelete("documents/{documentId:guid}")]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> DeleteDocument(Guid documentId, CancellationToken ct)
    {
        await knowledgeService.DeleteDocumentAsync(User.GetRequiredUserId(), documentId, HttpContext.TraceIdentifier, ct);
        return NoContent();
    }

    [HttpPost("collections/{collectionId:guid}/sync-diagnoses")]
    [RequirePermission(AgentsModule.Manage)]
    [EnableRateLimiting("agent")]
    [ProducesResponseType(typeof(SyncKnowledgeDiagnosesResponseDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<SyncKnowledgeDiagnosesResponseDto>> SyncAlertDiagnoses(
        Guid collectionId,
        CancellationToken ct) =>
        Ok(await knowledgeService.SyncAlertDiagnosesAsync(
            User.GetRequiredUserId(),
            collectionId,
            HttpContext.TraceIdentifier,
            ct));

    [HttpPost("search")]
    [RequirePermission(AgentsModule.Chat)]
    [EnableRateLimiting("agent")]
    [ProducesResponseType(typeof(IReadOnlyList<AgentKnowledgeSearchHitDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AgentKnowledgeSearchHitDto>>> Search(
        [FromBody] AgentKnowledgeSearchRequest request,
        CancellationToken ct) =>
        Ok(await knowledgeService.SearchAsync(User.GetRequiredUserId(), request, ct));
}
