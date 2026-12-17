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
    public const string PositionsImport = "positions.import";
    public const string PositionsExport = "positions.export";
    public const string Report = "positions.errors";
    public const string ScheduledPositionsExport = "transfers.scheduled_positions_export";
    internal const string Purpose = "positions-csv";
    internal const string ResourceType = "TransferBatch";

    public static readonly ModuleManifest Manifest = new(
        Key: "transfers", DisplayName: "岗位批处理",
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
        RegisterServices: services =>
        {
            services.AddScoped<PositionTransfers>();
            services.AddScoped<PositionImportService>();
            services.AddSingleton(new FilePurpose(Purpose, "岗位导入", [".csv"], FileCenterService.StagingRetentionHours,
                true, "CSV_REQUIRED", "岗位导入仅支持 UTF-8 CSV 文件"));
            services.AddSingleton(new FailedSourceRetention(PositionsImport, ResourceType, Purpose));
            services.AddSingleton(new HeavyJobType(PositionsImport));
            services.AddSingleton(new HeavyJobType(PositionsExport));
            services.AddSingleton(new HeavyJobType(ScheduledPositionsExport));
            services.AddJobHandler<ImportHandler>(PositionsImport);
            services.AddJobHandler<ErrorReportHandler>(Report);
            services.AddJobHandler<ExportHandler>(PositionsExport);
            services.AddJobHandler<ScheduledPositionsExportJobHandler>(ScheduledPositionsExport);
            services.AddSingleton(new SchedulableJobSpec(
                JobType: ScheduledPositionsExport,
                DisplayName: "定时导出岗位清单",
                ModuleKey: "transfers",
                CurrentPayloadVersion: 1,
                SupportedPayloadVersions: [1],
                ExecutionIdentity: ScheduleExecutionIdentity.Owner,
                DefaultMisfirePolicy: ScheduleMisfirePolicy.Skip,
                SupportsOverlap: false,
                AllowManualCreate: true,
                Description: "按负责人当前岗位导出权限与数据范围定时生成岗位 CSV 文件",
                ValidatePayload: ScheduledPositionsExportJobHandler.ValidatePayload));
        },
        ConfigureModel: model => model.ApplyConfiguration(new TransferBatchConfiguration()),
        BuiltInRoleMenus: new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["SYSTEMADMIN"] = ["btn.positions.import", "btn.positions.export"]
        },
        AuditMetadataKeys: ["rowCount"],
        IsRequired: false,
        Dependencies: ["organization", "jobs", "files", "audit", "permissions"],
        JobTypes: [PositionsImport, PositionsExport, Report, ScheduledPositionsExport]);
}
