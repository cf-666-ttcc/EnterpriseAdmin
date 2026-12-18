using System.Text.Json;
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
    AppDbContext db,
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

        await transfers.ExportAsync(
            ownerId.Value,
            new PositionExport("all", null, payload.DepartmentId, payload.IsActive, payload.Keyword, null, null, payload.Category),
            ct);
    }

    private async Task<Guid?> ResolveFallbackAdminIdAsync(CancellationToken ct) =>
        await (from ur in db.UserRoles
               join r in db.Roles on ur.RoleId equals r.Id
               join u in db.Users on ur.UserId equals u.Id
               where r.NormalizedName == "SYSTEMADMIN" && u.IsActive
               orderby u.CreatedAtUtc
               select (Guid?)u.Id)
            .FirstOrDefaultAsync(ct);
}
