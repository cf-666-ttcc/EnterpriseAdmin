using EnterpriseAdmin.Api.Common.Configuration;
using EnterpriseAdmin.Api.Common.Extensions;
using EnterpriseAdmin.Api.Data;

var builder = WebApplication.CreateBuilder(args);

// Structured JSON logging (never logs request bodies, cookies, or authorization headers)
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(options =>
{
    options.IncludeScopes = true;
    options.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
    options.UseUtcTimestamp = true;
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

// Explicit CLI production menu initializer (idempotent, safe for Production): `dotnet run -- --init-menus`
if (args.Contains("--init-menus", StringComparer.OrdinalIgnoreCase))
{
    await ProductionMenuInitializer.RunAsync(app.Services, app.Logger);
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
