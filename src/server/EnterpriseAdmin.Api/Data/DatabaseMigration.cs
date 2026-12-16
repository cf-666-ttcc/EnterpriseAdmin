using EnterpriseAdmin.Api.Modules;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Data;

internal static class DatabaseMigration
{
    internal static async Task ApplyAsync(AppDbContext db)
    {
        var migrations = db.Database.GetMigrations().ToArray();
        var applied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        if (migrations.Length == 0 || !applied.SequenceEqual(migrations.Take(applied.Length), StringComparer.Ordinal))
        {
            throw new InvalidOperationException(
                $"迁移历史与 {ModuleCatalog.Edition} 构建不匹配，已停止。旧版完整库请使用 Full 迁移工具，框架新装库请使用 Framework 迁移工具。请核对备份及迁移历史。");
        }

        if (applied.Length == 0 && await db.Database.SqlQueryRaw<bool>("""
            SELECT EXISTS (
                SELECT FROM pg_catalog.pg_class
                WHERE relnamespace = current_schema()::regnamespace
                  AND relkind IN ('r', 'p', 'v', 'm', 'f', 'S')
                  AND relname <> '__EFMigrationsHistory'
            ) AS "Value"
            """).SingleAsync())
        {
            throw new InvalidOperationException("目标 schema 非空且缺少已应用的迁移记录，已停止。请核对目标库、schema 和备份。");
        }

        await db.Database.MigrateAsync();
    }
}
