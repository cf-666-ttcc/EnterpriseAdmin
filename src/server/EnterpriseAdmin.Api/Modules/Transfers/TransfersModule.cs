using EnterpriseAdmin.Api.Modules.Audit.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Transfers.Jobs;
using EnterpriseAdmin.Api.Modules.Transfers.Persistence;
using EnterpriseAdmin.Api.Modules.Transfers.Services;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Transfers;

public static class TransfersModule
{
    public const string ModuleKey = "transfers";
    public const string PositionsImport = "positions.import";
    public const string PositionsExport = "positions.export";
    public const string Report = "positions.errors";
    internal const string Purpose = "positions-csv";
    internal const string ResourceType = "TransferBatch";

    public static readonly ModuleManifest Manifest = new(
        Key: ModuleKey, DisplayName: "岗位批处理",
        Permissions:
        [
            new(PositionsImport, "positions", "import", "导入岗位", true),
            new(PositionsExport, "positions", "export", "导出岗位", true),
        ],
        Menus:
        [
            new("btn.positions.import", MenuType.Button, "导入岗位", "menu.positions", null, null, null, PositionsImport, 40),
            new("btn.positions.export", MenuType.Button, "导出岗位", "menu.positions", null, null, null, PositionsExport, 50),
        ],

BuiltInRoleMenus: new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["SYSTEMADMIN"] = ["btn.positions.import", "btn.positions.export"]
        },
        AuditMetadataKeys: ["rowCount", "batchId"],
        IsRequired: false,
        Dependencies: ["organization", "jobs", "files", "audit", "permissions", "system"],
        JobTypes: [PositionsImport, PositionsExport, Report]);
    public static void RegisterServices(IServiceCollection services)
    {
        services.AddScoped<PositionTransfers>();
        services.AddScoped<PositionImportService>();
        services.AddScoped<PositionsTransferJobs>();
        services.AddScoped<IAuditTraceProvider, PositionImportAuditTraceProvider>();
        services.AddRecurringTaskHandler<PositionsExportRecurringHandler>();
        services.AddSingleton(new FilePurpose(Purpose, "岗位导入", [".csv"], FileCenterService.StagingRetentionHours,
            true, "CSV_REQUIRED", "岗位导入仅支持 UTF-8 CSV 文件"));
        services.AddSingleton(new FailedSourceRetention(PositionsImport, ResourceType, Purpose));
        services.AddJobResultAccess<PositionsTransferResultAccess>(PositionsImport);
        services.AddJobResultAccess<PositionsTransferResultAccess>(Report);
        services.AddJobResultAccess<PositionsTransferResultAccess>(PositionsExport);
        services.AddJobRetryDispatcher<PositionsImportRetryDispatcher>(PositionsImport);
    }

    public static void ConfigureModel(ModelBuilder model) => model.ApplyConfiguration(new TransferBatchConfiguration());
}
