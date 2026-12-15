using System.Data;
using EnterpriseAdmin.Api.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace EnterpriseAdmin.Api.Common.Persistence;

/// <summary>
/// Bounded retry helper for PostgreSQL Serializable transactions (SQLSTATE 40001).
/// On non-relational providers (e.g., EF Core InMemory unit tests), runs the operation directly once.
/// </summary>
public static class PostgresRetry
{
    public const int DefaultMaxAttempts = 3;

    public static bool IsSerializationFailure(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException { SqlState: PostgresErrorCodes.SerializationFailure })
            {
                return true;
            }
        }

        return false;
    }

    public static async Task ExecuteSerializableAsync(
        AppDbContext dbContext,
        Func<CancellationToken, Task> action,
        CancellationToken ct,
        int maxAttempts = DefaultMaxAttempts)
    {
        await ExecuteSerializableAsync(
            dbContext,
            async token =>
            {
                await action(token);
                return true;
            },
            ct,
            maxAttempts);
    }

    public static async Task<T> ExecuteSerializableAsync<T>(
        AppDbContext dbContext,
        Func<CancellationToken, Task<T>> action,
        CancellationToken ct,
        int maxAttempts = DefaultMaxAttempts)
    {
        if (!dbContext.Database.IsRelational())
        {
            return await action(ct);
        }

        var attempts = Math.Max(1, maxAttempts);
        for (var attempt = 1; ; attempt++)
        {
            if (attempt > 1)
            {
                dbContext.ChangeTracker.Clear();
            }

            try
            {
                await using var tx = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
                var result = await action(ct);
                await tx.CommitAsync(ct);
                return result;
            }
            catch (Exception ex) when (attempt < attempts && IsSerializationFailure(ex))
            {
                dbContext.ChangeTracker.Clear();
                var delayMs = Random.Shared.Next(15, 50) * attempt;
                await Task.Delay(delayMs, ct);
            }
        }
    }
}
