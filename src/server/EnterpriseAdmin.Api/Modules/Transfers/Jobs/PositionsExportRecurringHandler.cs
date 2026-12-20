using System.Text.Json;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Common.Identity;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Transfers.Dtos;
using EnterpriseAdmin.Api.Modules.Transfers.Services;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Transfers.Jobs;

internal sealed record PositionExportRecurringPayload(
    Guid? DepartmentId = null,
    bool? IsActive = null,
    string? Keyword = null,
    string? Category = null);

internal sealed class PositionsExportRecurringHandler(
    IIdentityRoleReader identityRoles,
    PositionTransfers transfers) : IRecurringTaskHandler
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public RecurringTaskTemplateDescriptor Descriptor { get; } = new(
        TemplateKey: TransfersModule.PositionsExport,
        DisplayName: "岗位定时导出",
        Description: "按筛选条件周期生成岗位 CSV 导出任务，创建人可在任务中心下载导出文件。",
        DefaultCron: "0 2 * * *",
        DefaultPayloadJson: """{"isActive":true}""",
        OwnerModuleKey: TransfersModule.ModuleKey);

    public async Task ExecuteAsync(RecurringTaskExecutionContext context, CancellationToken ct)
    {
        var payload = string.IsNullOrWhiteSpace(context.PayloadJson)
            ? new PositionExportRecurringPayload()
            : JsonSerializer.Deserialize<PositionExportRecurringPayload>(context.PayloadJson, JsonOptions)
                ?? new PositionExportRecurringPayload();

        var ownerId = context.CreatedById ?? await ResolveFallbackAdminIdAsync(ct);
        if (!ownerId.HasValue)
        {
            return;
        }

        await transfers.ExportAsync(new ExportPositionsCommand(
            ownerId.Value,
            new PositionExport("all", null, payload.DepartmentId, payload.IsActive, payload.Keyword, null, null, payload.Category),
            null), ct);
    }

    [AllowUnscopedQuery("Recurring export fallback resolves an active SystemAdmin owner when the task has no creator.")]
    private async Task<Guid?> ResolveFallbackAdminIdAsync(CancellationToken ct)
    {
        var ids = await identityRoles.GetActiveSystemAdminIdsAsync(ct);
        return ids.Count > 0 ? ids[0] : null;
    }
}
