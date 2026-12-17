using System.Net.Http.Json;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Auth.Dtos;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
#if INCLUDE_EXAMPLE_MODULES
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
#endif
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Schedules.Services;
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
    private readonly bool _seedDatabase;
    private readonly string _schema = $"suite_{Guid.NewGuid():N}";
    private readonly string _password = $"Test1!{Guid.NewGuid():N}";
    private bool _schemaCreated;
    private bool _hostInitialized;
    private int _commandCount;
    private readonly SaveBarrier _saveBarrier = new();

    public void SynchronizeAvatarWrites() => _saveBarrier.SynchronizeAvatars = true;
    internal Action<AppDbContext>? AfterTransactionalSave { set => _saveBarrier.AfterTransactionalSave = value; }
    internal bool DisableFileStorage { get; init; }
    internal TimeProvider? CustomTimeProvider { get; init; }
    internal string? RequireRestartKeys { get; init; }
    internal IReadOnlyList<IModulePreconditionCheck>? ExtraPreconditionChecks { get; init; }

    public PostgresApp() : this(seedDatabase: true)
    {
    }

    private PostgresApp(bool seedDatabase)
    {
        _seedDatabase = seedDatabase;
    }

    public static PostgresApp CreateUnseeded() => new(seedDatabase: false);

    internal int CommandCount => Volatile.Read(ref _commandCount);
    internal string SchemaName => _schema;
    internal string SeedPassword => _password;
    internal static string TestConnection => Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION")
        ?? throw new InvalidOperationException("TEST_POSTGRES_CONNECTION is required in CI.");
    private string ConnectionString => new NpgsqlConnectionStringBuilder(TestConnection)
    {
        SearchPath = _schema,
        MaxPoolSize = 10
    }.ConnectionString;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:DefaultConnection", ConnectionString);
        builder.UseSetting("SEED_DEFAULT_PASSWORD", _password);
        builder.UseSetting("Exports:MaxRows", "100");
        builder.UseSetting("Exports:RetentionDays", "14");
        builder.UseSetting("Storage:LocalPath", Path.Combine(Path.GetTempPath(), _schema));
        if (!string.IsNullOrWhiteSpace(RequireRestartKeys))
        {
            builder.UseSetting("Modules:RequireRestartKeys", RequireRestartKeys);
        }
        builder.ConfigureServices(services =>
        {
            // Tests explicitly advance one job or schedule scan at a time.
            if (CustomTimeProvider is not null)
            {
                var existingClock = services.FirstOrDefault(s => s.ServiceType == typeof(TimeProvider));
                if (existingClock is not null) services.Remove(existingClock);
                services.AddSingleton(CustomTimeProvider);
            }
            if (ExtraPreconditionChecks is { Count: > 0 })
            {
                foreach (var check in ExtraPreconditionChecks)
                {
                    services.AddSingleton<IModulePreconditionCheck>(check);
                }
            }
            if (DisableFileStorage)
                services.Remove(services.Single(s => s.ServiceType == typeof(IFileStorage)));
            services.Remove(services.Single(s => s.ServiceType == typeof(IHostedService)
                && s.ImplementationType == typeof(JobWorkerService)));
            services.Remove(services.Single(s => s.ServiceType == typeof(IHostedService)
                && s.ImplementationType == typeof(OutboxDispatcherService)));
            var scheduleWorker = services.FirstOrDefault(s => s.ServiceType == typeof(IHostedService)
                && s.ImplementationType == typeof(ScheduleWorkerService));
            if (scheduleWorker is not null) services.Remove(scheduleWorker);
            services.AddSingleton<OutboxDispatcherService>();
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
                .AddInterceptors(sp.GetRequiredService<AuthCommitInterceptor>(), sp.GetRequiredService<AuditingAndConcurrencyInterceptor>(), _saveBarrier));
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
        host.Services.GetRequiredService<ModuleStartupReconciler>().ReconcileAsync(default).GetAwaiter().GetResult();
        if (_seedDatabase)
        {
            SeedData.RunAsync(host.Services, host.Services.GetRequiredService<IConfiguration>(), NullLogger.Instance)
                .GetAwaiter().GetResult();
        }
        _hostInitialized = true;
        return host;
    }

    public override async ValueTask DisposeAsync()
    {
        if (_schemaCreated)
        {
            if (_hostInitialized)
            {
                var storage = Services.GetService<IFileStorage>();
                if (storage is not null)
                {
                    await using var db = CreateDb();
                    foreach (var key in await db.Files.Select(f => f.StorageKey).ToListAsync())
                    {
                        await storage.DeleteAsync(key, default);
                    }
                }
            }
            // Only this fixture's randomly named schema belongs to the test run.
            await using var connection = new NpgsqlConnection(ConnectionString);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand($"DROP SCHEMA IF EXISTS {new NpgsqlCommandBuilder().QuoteIdentifier(_schema)} CASCADE", connection);
            await command.ExecuteNonQueryAsync();
            await connection.CloseAsync();
            NpgsqlConnection.ClearPool(connection);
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

    public Task<HttpClient> LoginAsync(string userName) => LoginAsync(userName, _password);

    public async Task<HttpClient> LoginAsync(string userName, string password)
    {
        var client = CreateClient();
        async Task RefreshTokenAsync()
        {
            var csrf = await client.GetFromJsonAsync<CsrfTokenResponse>("/api/v1/auth/csrf");
            client.DefaultRequestHeaders.Remove(csrf!.HeaderName);
            client.DefaultRequestHeaders.Add(csrf.HeaderName, csrf.Token);
        }

        await RefreshTokenAsync();
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { userName, password });
        login.EnsureSuccessStatusCode();
        await RefreshTokenAsync();
        return client;
    }

    private sealed class SaveBarrier : SaveChangesInterceptor
    {
        public bool SynchronizeAvatars { get; set; }
        public Action<AppDbContext>? AfterTransactionalSave { get; set; }
        private readonly TaskCompletionSource _bothSaving = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _arrivals;

        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default)
        {
            if (eventData.Context is AppDbContext db && db.Database.CurrentTransaction != null)
                AfterTransactionalSave?.Invoke(db);
            return ValueTask.FromResult(result);
        }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var tracker = eventData.Context!.ChangeTracker;
            var synchronize = SynchronizeAvatars && tracker.Entries<ApplicationUser>()
                .Any(e => e.Property(u => u.AvatarRowVersion).IsModified);
#if INCLUDE_EXAMPLE_MODULES
            synchronize |= tracker.Entries<ExpenseAction>()
                .Any(e => e.State == EntityState.Added && e.Entity.Action == "Approved");
#endif
            if (synchronize)
            {
                if (Interlocked.Increment(ref _arrivals) == 2) _bothSaving.SetResult();
                await _bothSaving.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            }
            return result;
        }
    }
}
