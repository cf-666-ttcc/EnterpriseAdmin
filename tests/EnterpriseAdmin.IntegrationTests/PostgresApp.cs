using System.Diagnostics;
using System.Net.Http.Json;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Auth.Dtos;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System.Services;
#if INCLUDE_EXAMPLE_MODULES
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
#endif
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Testcontainers.PostgreSql;

namespace EnterpriseAdmin.IntegrationTests;

public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION"))
            && !string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase)
            && !PostgresApp.IsDockerAvailable())
        {
            Skip = "Set TEST_POSTGRES_CONNECTION or start Docker to run PostgreSQL integration tests via Testcontainers.";
        }
    }
}

public sealed class PostgresApp : WebApplicationFactory<Program>
{
    private static readonly Lock ContainerGate = new();
    private static readonly Lazy<bool> DockerAvailable = new(ProbeDockerDaemon);
    private static PostgreSqlContainer? _sharedContainer;
    private static string? _containerConnectionString;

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
    internal bool DisableOpenApi { get; init; }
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

    public static PostgresApp CreateUnseeded(bool disableOpenApi = false) =>
        new(seedDatabase: false) { DisableOpenApi = disableOpenApi };

    internal int CommandCount => Volatile.Read(ref _commandCount);

    private static readonly string[] StructuredLogTables =
    [
        "audit_events",
        "login_logs",
        "exception_logs",
        "diff_logs",
        "request_logs",
        "message_logs",
        "event_logs",
        "file_logs"
    ];

    private static bool IsStructuredLogInsert(string? sql)
    {
        if (string.IsNullOrWhiteSpace(sql))
        {
            return false;
        }

        var statements = sql.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (statements.Length == 0)
        {
            return false;
        }

        foreach (var stmt in statements)
        {
            if (!stmt.StartsWith("INSERT INTO ", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var matched = false;
            foreach (var table in StructuredLogTables)
            {
                if (stmt.StartsWith($"INSERT INTO {table} ", StringComparison.OrdinalIgnoreCase)
                    || stmt.StartsWith($"INSERT INTO \"{table}\" ", StringComparison.OrdinalIgnoreCase))
                {
                    matched = true;
                    break;
                }
            }

            if (!matched)
            {
                return false;
            }
        }

        return true;
    }
    internal string SchemaName => _schema;
    internal string SeedPassword => _password;
    internal static string TestConnection => ResolveTestConnection();

    private string ConnectionString => new NpgsqlConnectionStringBuilder(TestConnection)
    {
        SearchPath = _schema,
        MaxPoolSize = 10
    }.ConnectionString;

    internal static bool IsDockerAvailable() => DockerAvailable.Value;

    private static bool ProbeDockerDaemon()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = "docker",
                Arguments = "info --format {{.ServerVersion}}",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            if (process is null)
            {
                return false;
            }
            if (!process.WaitForExit(3000))
            {
                process.Kill(entireProcessTree: true);
                return false;
            }
            return process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static string ResolveTestConnection()
    {
        var explicitConn = Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION");
        if (!string.IsNullOrWhiteSpace(explicitConn))
        {
            return explicitConn;
        }

        if (string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("TEST_POSTGRES_CONNECTION is required in CI.");
        }

        lock (ContainerGate)
        {
            if (_containerConnectionString is not null)
            {
                return _containerConnectionString;
            }

            var container = new PostgreSqlBuilder("postgres:16-alpine")
                .WithDatabase("enterprise_admin_test")
                .WithUsername("postgres")
                .WithPassword("postgres")
                .Build();
            container.StartAsync().GetAwaiter().GetResult();
            _sharedContainer = container;
            _containerConnectionString = container.GetConnectionString();
            using (var migrationDb = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseNpgsql(_containerConnectionString).Options))
            {
                migrationDb.Database.Migrate();
            }
            AppDomain.CurrentDomain.ProcessExit += (_, _) =>
            {
                _sharedContainer?.DisposeAsync().AsTask().GetAwaiter().GetResult();
            };
            return _containerConnectionString;
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:DefaultConnection", ConnectionString);
        builder.UseSetting("SEED_DEFAULT_PASSWORD", _password);
        builder.UseSetting("Exports:MaxRows", "100");
        builder.UseSetting("Exports:RetentionDays", "14");
        builder.UseSetting("Storage:LocalPath", Path.Combine(Path.GetTempPath(), _schema));
        builder.UseSetting("Hangfire:SchemaName", $"{_schema}_hf");
        builder.UseSetting("Hangfire:EnableServer", "false");
        builder.UseSetting("EventBus:Schema", $"{_schema}_cap");
        builder.UseSetting("EventBus:DefaultGroupName", _schema);
        if (!string.IsNullOrWhiteSpace(RequireRestartKeys))
        {
            builder.UseSetting("Modules:RequireRestartKeys", RequireRestartKeys);
        }
        if (DisableOpenApi)
        {
            builder.UseSetting("OpenApi:Enabled", "false");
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
            // Hosted background services (Hangfire server / CAP consumer) are disabled in test host configuration;
            // tests invoke jobs or subscribers explicitly as needed.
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
                .LogTo(
                    (eventId, _) => eventId == RelationalEventId.CommandExecuted,
                    eventData =>
                    {
                        if (eventData is CommandExecutedEventData cmd && IsStructuredLogInsert(cmd.Command.CommandText))
                        {
                            return;
                        }
                        Interlocked.Increment(ref _commandCount);
                    })
                .AddInterceptors(
                    sp.GetRequiredService<AuthCommitInterceptor>(),
                    sp.GetRequiredService<AuditingAndConcurrencyInterceptor>(),
                    sp.GetRequiredService<DataDiffSaveChangesInterceptor>(),
                    sp.GetRequiredService<NotificationCommitInterceptor>(),
                    _saveBarrier));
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
            var cb = new NpgsqlCommandBuilder();
            foreach (var s in new[] { _schema, $"{_schema}_hf", $"{_schema}_cap" })
            {
                await using var command = new NpgsqlCommand($"DROP SCHEMA IF EXISTS {cb.QuoteIdentifier(s)} CASCADE", connection);
                await command.ExecuteNonQueryAsync();
            }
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

    public static async Task WaitUntilAsync(Func<Task<bool>> condition, int timeoutMs = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            if (await condition())
            {
                return;
            }

            await Task.Delay(50);
        }
    }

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
