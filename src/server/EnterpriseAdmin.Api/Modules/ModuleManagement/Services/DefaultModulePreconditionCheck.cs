using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.ModuleManagement.Services;

/// <summary>
/// Global precondition check verifying no pending EF Core migrations exist before enabling optional modules.
/// </summary>
public sealed class PendingMigrationsPreconditionCheck(AppDbContext db) : IModulePreconditionCheck
{
    public string ModuleKey => "*";

    public async Task<IReadOnlyList<ModulePreconditionResult>> EvaluateEnableAsync(CancellationToken ct)
    {
        if (!db.Database.IsRelational())
        {
            return [];
        }

        var pending = (await db.Database.GetPendingMigrationsAsync(ct)).ToList();
        if (pending.Count == 0)
        {
            return [];
        }

        return
        [
            new ModulePreconditionResult(
                Passed: false,
                Code: "PENDING_MIGRATIONS",
                Message: $"数据库存在 {pending.Count} 项未执行的迁移（如 {pending[0]}），请先执行迁移后再启用模块")
        ];
    }
}

/// <summary>
/// Verifies file storage availability before enabling the optional "files" module.
/// </summary>
public sealed class FilesModulePreconditionCheck(IFileStorage? fileStorage = null) : IModulePreconditionCheck
{
    public string ModuleKey => "files";

    public Task<IReadOnlyList<ModulePreconditionResult>> EvaluateEnableAsync(CancellationToken ct)
    {
        if (fileStorage is not null)
        {
            return Task.FromResult<IReadOnlyList<ModulePreconditionResult>>([]);
        }

        IReadOnlyList<ModulePreconditionResult> results =
        [
            new ModulePreconditionResult(
                Passed: false,
                Code: "FILE_STORAGE_DISABLED",
                Message: "当前环境未配置或未启用文件存储服务，无法启用文件中心模块")
        ];
        return Task.FromResult(results);
    }
}
