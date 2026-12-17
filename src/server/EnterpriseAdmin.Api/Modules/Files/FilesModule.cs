using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;

namespace EnterpriseAdmin.Api.Modules.Files;

public static class FilesModule
{
    public const string FilesManage = "files.manage";

    public static readonly ModuleManifest Manifest = new(
        Key: "files",
        DisplayName: "文件中心",
        Permissions:
        [
            new(FilesManage, "files", "manage", "查看文件存储容量与清理统计", false),
        ],
        Menus:
        [
            new("menu.files", MenuType.Menu, "我的文件", null, "/files", "FilesPage", "FolderOpenOutlined", null, 32, IsVisible: true, IsPublic: true),
        ],
        RegisterServices: services =>
        {
            services.AddScoped<IModulePreconditionCheck, FilesModulePreconditionCheck>();
        },
        AuditMetadataKeys: ["fileId", "fileName", "sizeBytes"],
        IsRequired: false,
        Dependencies: ["core", "system", "audit"]);
}
