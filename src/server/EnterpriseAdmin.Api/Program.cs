using System.Text.Encodings.Web;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Configuration;
using EnterpriseAdmin.Api.Common.Extensions;
using EnterpriseAdmin.Api.Data;

var builder = WebApplication.CreateBuilder(args);

// Structured JSON logging with W3C TraceId/SpanId (never logs request bodies, cookies, or authorization headers)
builder.Logging.ClearProviders();
builder.Logging.Configure(options =>
{
    options.ActivityTrackingOptions = ActivityTrackingOptions.TraceId
        | ActivityTrackingOptions.SpanId
        | ActivityTrackingOptions.ParentId;
});
builder.Logging.AddJsonConsole(options =>
{
    options.IncludeScopes = true;
    options.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
    options.UseUtcTimestamp = true;
    options.JsonWriterOptions = new JsonWriterOptions
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Indented = builder.Environment.IsDevelopment()
    };
});

// Request size limit driven by Limits:MaxRequestBodyBytes (default 1 MB)
var maxRequestBodyBytes = builder.Configuration.GetValue("Limits:MaxRequestBodyBytes", 1L * 1024 * 1024);
builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = Math.Max(64 * 1024, maxRequestBodyBytes);
});

builder.Services
    .AddEnterpriseAdminCore(builder.Configuration, builder.Environment)
    .AddEnterpriseAdminModules();

var app = builder.Build();

if (args.Contains("--migrate", StringComparer.OrdinalIgnoreCase))
{
    using var scope = app.Services.CreateScope();
    await DatabaseMigration.ApplyAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    return;
}

// Explicit CLI one-time production admin bootstrap: `dotnet EnterpriseAdmin.Api.dll --bootstrap-admin`
if (args.Contains("--bootstrap-admin", StringComparer.OrdinalIgnoreCase))
{
    var bootstrapResult = await ProductionAdminBootstrap.RunFromConfigurationAsync(
        app.Services,
        app.Configuration,
        app.Logger);
    if (!bootstrapResult.Succeeded)
    {
        Environment.ExitCode = 1;
    }

    return;
}

// Explicit CLI production menu initializer (idempotent, safe for Production):
// `dotnet EnterpriseAdmin.Api.dll --init-menus [--preview|--dry-run]`
if (args.Contains("--init-menus", StringComparer.OrdinalIgnoreCase))
{
    var preview = args.Contains("--preview", StringComparer.OrdinalIgnoreCase)
        || args.Contains("--dry-run", StringComparer.OrdinalIgnoreCase);
    var initResult = await ProductionMenuInitializer.RunAsync(app.Services, app.Logger, preview);
    if (initResult.HasConflicts)
    {
        Environment.ExitCode = 1;
    }

    return;
}

// Explicit CLI seed command (strictly Development-only): `dotnet run -- --seed`
if (args.Contains("--seed", StringComparer.OrdinalIgnoreCase))
{
    StartupConfigValidator.EnsureSeedAllowed(app.Environment.IsDevelopment());
    await SeedData.RunAsync(app.Services, app.Configuration, app.Logger);
    return;
}

app.UseEnterpriseAdminPipeline();
app.MapEnterpriseAdminEndpoints();
app.Run();

public partial class Program;
