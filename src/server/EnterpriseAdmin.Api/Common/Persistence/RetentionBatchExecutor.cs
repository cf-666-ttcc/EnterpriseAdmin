using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Common.Persistence;

public static class RetentionBatchExecutor
{
    public static async Task<long> DeleteAsync<TEntity>(
        DbContext db,
        DbSet<TEntity> set,
        IQueryable<TEntity> filteredQuery,
        Expression<Func<TEntity, Guid>> keySelector,
        int batchSize,
        int maxRows,
        CancellationToken ct)
        where TEntity : class
    {
        var effectiveBatch = Math.Clamp(batchSize, 1, 5000);
        var effectiveCap = Math.Max(effectiveBatch, maxRows);
        long deleted = 0;
        while (deleted < effectiveCap)
        {
            var take = (int)Math.Min(effectiveBatch, effectiveCap - deleted);
            int affected;
            if (db.Database.IsRelational())
            {
                var ids = await filteredQuery.OrderBy(keySelector).Select(keySelector).Take(take).ToListAsync(ct);
                if (ids.Count == 0) break;
                var parameter = keySelector.Parameters[0];
                var body = keySelector.Body;
                var contains = Expression.Call(
                    typeof(Enumerable),
                    nameof(Enumerable.Contains),
                    [typeof(Guid)],
                    Expression.Constant(ids),
                    body);
                var predicate = Expression.Lambda<Func<TEntity, bool>>(contains, parameter);
                affected = await set.Where(predicate).ExecuteDeleteAsync(ct);
            }
            else
            {
                var batch = await filteredQuery.OrderBy(keySelector).Take(take).ToListAsync(ct);
                if (batch.Count == 0) break;
                affected = batch.Count;
                set.RemoveRange(batch);
                await db.SaveChangesAsync(ct);
            }

            if (affected == 0) break;
            deleted += affected;
        }

        return deleted;
    }
}
