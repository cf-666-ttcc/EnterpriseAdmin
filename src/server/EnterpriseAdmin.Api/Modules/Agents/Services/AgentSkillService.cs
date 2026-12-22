using System.Text.RegularExpressions;
using EnterpriseAdmin.Agents.Context;
using EnterpriseAdmin.Agents.Security;
using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Agents.Dtos;
using EnterpriseAdmin.Api.Modules.Agents.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Agents.Services;

public sealed partial class AgentSkillService(
    AppDbContext db,
    IAuthorizationScopeService authScope,
    TimeProvider clock)
{
    public async Task<IReadOnlyList<AgentSkillDto>> ListAsync(Guid userId, CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        var rows = await db.AgentSkills.AsNoTracking()
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.Name)
            .ToListAsync(ct);
        return rows.Select(MapDto).ToList();
    }

    public async Task<AgentSkillDto> CreateAsync(
        Guid userId,
        CreateAgentSkillRequest request,
        string traceId,
        CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        _ = traceId;
        var name = request.Name.Trim();
        var slug = NormalizeAndValidateSlug(request.Slug);
        await EnsureUniqueAsync(name, slug, excludeId: null, ct);

        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var entity = new AgentSkillRecord
        {
            Id = Guid.CreateVersion7(),
            Name = name,
            Slug = slug,
            Category = request.Category.Trim(),
            Description = request.Description.Trim(),
            ContentMarkdown = request.ContentMarkdown.Trim(),
            RequiredPermission = TrimOrNull(request.RequiredPermission),
            IsEnabled = request.IsEnabled,
            SortOrder = request.SortOrder,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc,
            RowVersion = Guid.NewGuid()
        };

        db.AgentSkills.Add(entity);
        await db.SaveChangesAsync(ct);
        return MapDto(entity);
    }

    public async Task<AgentSkillDto> UpdateAsync(
        Guid userId,
        Guid id,
        UpdateAgentSkillRequest request,
        string traceId,
        CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        _ = traceId;
        var entity = await db.AgentSkills.FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw ApiException.NotFound("AGENT_SKILL_NOT_FOUND", "运维手册（Runbook）配置不存在");

        entity.CheckVersion(request.RowVersion);
        var name = request.Name.Trim();
        var slug = NormalizeAndValidateSlug(request.Slug);
        await EnsureUniqueAsync(name, slug, excludeId: id, ct);

        entity.Name = name;
        entity.Slug = slug;
        entity.Category = request.Category.Trim();
        entity.Description = request.Description.Trim();
        entity.ContentMarkdown = request.ContentMarkdown.Trim();
        entity.RequiredPermission = TrimOrNull(request.RequiredPermission);
        entity.IsEnabled = request.IsEnabled;
        entity.SortOrder = request.SortOrder;
        entity.UpdatedAtUtc = clock.GetUtcNow().UtcDateTime;
        entity.RowVersion = Guid.NewGuid();

        await db.SaveChangesAsync(ct);
        return MapDto(entity);
    }

    public async Task DeleteAsync(Guid userId, Guid id, string traceId, CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        _ = traceId;
        var entity = await db.AgentSkills.FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw ApiException.NotFound("AGENT_SKILL_NOT_FOUND", "运维手册（Runbook）配置不存在");

        db.AgentSkills.Remove(entity);
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<AgentRunbookItem>> LoadPermittedRunbooksAsync(
        IAgentUserContext userContext,
        CancellationToken ct,
        IReadOnlySet<Guid>? allowedSkillIds = null)
    {
        if (allowedSkillIds is { Count: 0 })
        {
            return [];
        }

        var rows = await db.AgentSkills.AsNoTracking()
            .Where(x => x.IsEnabled)
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.Name)
            .ToListAsync(ct);

        return rows
            .Where(x => allowedSkillIds is null || allowedSkillIds.Contains(x.Id))
            .Where(x => string.IsNullOrWhiteSpace(x.RequiredPermission) || userContext.HasPermission(x.RequiredPermission))
            .Select(x => new AgentRunbookItem(x.Slug, x.Name, x.Category, x.Description, x.ContentMarkdown))
            .ToList();
    }

    public Task<int> CountEnabledAsync(CancellationToken ct) =>
        db.AgentSkills.AsNoTracking().CountAsync(x => x.IsEnabled, ct);

    private async Task EnsureUniqueAsync(string name, string slug, Guid? excludeId, CancellationToken ct)
    {
        var existing = await db.AgentSkills.AsNoTracking()
            .Where(x => !excludeId.HasValue || x.Id != excludeId.Value)
            .Select(x => new { x.Name, x.Slug })
            .ToListAsync(ct);

        if (existing.Any(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw ApiException.Conflict("AGENT_SKILL_NAME_EXISTS", "已存在同名的运维手册（Runbook）");
        }

        if (existing.Any(x => string.Equals(x.Slug, slug, StringComparison.OrdinalIgnoreCase)))
        {
            throw ApiException.Conflict("AGENT_SKILL_SLUG_EXISTS", "已存在相同 Slug 的运维手册（Runbook）");
        }
    }

    private static string NormalizeAndValidateSlug(string rawSlug)
    {
        var normalized = rawSlug.Trim().ToLowerInvariant();
        if (!SlugRegex().IsMatch(normalized))
        {
            throw ApiException.BadRequest(
                "AGENT_SKILL_SLUG_INVALID",
                "Runbook Slug 须为 2-64 位小写字母、数字、下划线或连字符，且以字母或数字开头");
        }

        return normalized;
    }

    private static string? TrimOrNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static AgentSkillDto MapDto(AgentSkillRecord r) => new(
        Id: r.Id,
        Name: r.Name,
        Slug: r.Slug,
        Category: r.Category,
        Description: r.Description,
        ContentMarkdown: r.ContentMarkdown,
        RequiredPermission: r.RequiredPermission,
        IsEnabled: r.IsEnabled,
        SortOrder: r.SortOrder,
        CreatedAtUtc: r.CreatedAtUtc,
        UpdatedAtUtc: r.UpdatedAtUtc,
        RowVersion: r.RowVersion.ToString("D"));

    [GeneratedRegex(@"^[a-z0-9][a-z0-9_-]{1,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex SlugRegex();
}
