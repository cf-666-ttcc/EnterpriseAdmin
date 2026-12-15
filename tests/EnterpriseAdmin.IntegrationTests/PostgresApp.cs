using System.Net.Http.Json;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Auth.Dtos;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace EnterpriseAdmin.IntegrationTests;

public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION"))
            && !string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase))
        {
            Skip = "Set TEST_POSTGRES_CONNECTION to a dedicated PostgreSQL test database.";
        }
    }
}

public sealed class PostgresApp : WebApplicationFactory<Program>
{
    private readonly string _schema = $"suite_{Guid.NewGuid():N}";
    private readonly string _password = $"Test1!{Guid.NewGuid():N}";
    private bool _schemaCreated;
    private int _commandCount;
    internal int CommandCount => Volatile.Read(ref _commandCount);
    internal static string TestConnection => Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION")
        ?? throw new InvalidOperationException("TEST_POSTGRES_CONNECTION is required in CI.");
    private string ConnectionString => new NpgsqlConnectionStringBuilder(TestConnection)
    {
        SearchPath = _schema
    }.ConnectionString;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:DefaultConnection", ConnectionString);
        builder.UseSetting("SEED_DEFAULT_PASSWORD", _password);
        builder.UseSetting("Exports:MaxRows", "100");
        builder.UseSetting("Exports:RetentionDays", "14");
        builder.UseSetting("Storage:LocalPath", Path.Combine(Path.GetTempPath(), _schema));
        builder.ConfigureServices(services =>
        {
            // Tests explicitly advance one job at a time.
            services.Remove(services.Single(s => s.ServiceType == typeof(IHostedService)
                && s.ImplementationType == typeof(JobWorkerService)));
            services.Remove(services.Single(s => s.ServiceType == typeof(IHostedService)
                && s.ImplementationType == typeof(OutboxDispatcherService)));
            services.AddSingleton<OutboxDispatcherService>();
            var barrier = new ApprovalBarrier();
            var dbDescriptors = services
                .Where(s => s.ServiceType == typeof(AppDbContext)
                    || s.ServiceType == typeof(DbContextOptions<AppDbContext>)
                    || s.ServiceType == typeof(DbContextOptions)
                    || (s.ServiceType.IsGenericType
                        && s.ServiceType.GenericTypeArguments.Contains(typeof(AppDbContext))))
                .ToList();
            foreach (var descriptor in dbDescriptors)
            {
                services.Remove(descriptor);
            }
            services.AddDbContext<AppDbContext>((sp, options) => options.UseNpgsql(ConnectionString)
                .LogTo((eventId, _) => eventId == RelationalEventId.CommandExecuted, _ => Interlocked.Increment(ref _commandCount))
                .AddInterceptors(sp.GetRequiredService<AuthCommitInterceptor>(), sp.GetRequiredService<AuditingAndConcurrencyInterceptor>(), barrier));
        });
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = base.CreateHost(builder);
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        using var connection = new NpgsqlConnection(ConnectionString);
        connection.Open();
        using var command = new NpgsqlCommand($"CREATE SCHEMA {new NpgsqlCommandBuilder().QuoteIdentifier(_schema)}", connection);
        command.ExecuteNonQuery();
        _schemaCreated = true;
        db.Database.Migrate();
        SeedData.RunAsync(host.Services, host.Services.GetRequiredService<IConfiguration>(), NullLogger.Instance)
            .GetAwaiter().GetResult();
        return host;
    }

    public override async ValueTask DisposeAsync()
    {
        if (_schemaCreated)
        {
            await using var db = CreateDb();
            var storage = Services.GetRequiredService<IFileStorage>();
            foreach (var key in await db.Files.Select(f => f.StorageKey).ToListAsync())
            {
                await storage.DeleteAsync(key, default);
            }
            // Only this fixture's randomly named schema belongs to the test run.
            await using var connection = new NpgsqlConnection(ConnectionString);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand($"DROP SCHEMA {new NpgsqlCommandBuilder().QuoteIdentifier(_schema)} CASCADE", connection);
            await command.ExecuteNonQueryAsync();
            _schemaCreated = false;
        }
        await base.DisposeAsync();
    }

    public AppDbContext CreateDb()
    {
        _ = Services; // Start the test host and initialize its schema before opening a separate context.
        return new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(ConnectionString)
            .AddInterceptors(Services.GetRequiredService<AuthCommitInterceptor>(), Services.GetRequiredService<AuditingAndConcurrencyInterceptor>()).Options);
    }

    public async Task<HttpClient> LoginAsync(string userName)
    {
        var client = CreateClient();
        async Task RefreshTokenAsync()
        {
            var csrf = await client.GetFromJsonAsync<CsrfTokenResponse>("/api/v1/auth/csrf");
            client.DefaultRequestHeaders.Remove(csrf!.HeaderName);
            client.DefaultRequestHeaders.Add(csrf.HeaderName, csrf.Token);
        }

        await RefreshTokenAsync();
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { userName, password = _password });
        login.EnsureSuccessStatusCode();
        await RefreshTokenAsync();
        return client;
    }

    private sealed class ApprovalBarrier : SaveChangesInterceptor
    {
        private readonly TaskCompletionSource _bothSaving = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _arrivals;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<ExpenseAction>()
                .Any(e => e.State == EntityState.Added && e.Entity.Action == "Approved"))
            {
                if (Interlocked.Increment(ref _arrivals) == 2) _bothSaving.SetResult();
                await _bothSaving.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            }
            return result;
        }
    }
}
