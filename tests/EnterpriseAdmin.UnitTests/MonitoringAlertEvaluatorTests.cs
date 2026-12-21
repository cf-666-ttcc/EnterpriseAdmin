using EnterpriseAdmin.Api.Common.Observability;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Audit.Contracts;
using EnterpriseAdmin.Api.Modules.Monitoring.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace EnterpriseAdmin.UnitTests;

public sealed class MonitoringAlertEvaluatorTests
{
    [Fact]
    public async Task EnsureDefaultRulesExist_IsIdempotent()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"MonitoringRules_{Guid.NewGuid():N}")
            .Options;
        await using var db = new AppDbContext(options);
        var evaluator = new MonitoringAlertEvaluator(
            db,
            new MonitoringSnapshotStore(),
            new RuntimeHttpMetricsStore(),
            new NoopAuditWriter(),
            NullLogger<MonitoringAlertEvaluator>.Instance);

        await evaluator.EnsureDefaultRulesExistAsync(DateTime.UtcNow, CancellationToken.None);
        var firstCount = await db.AlertRules.CountAsync();
        await evaluator.EnsureDefaultRulesExistAsync(DateTime.UtcNow.AddMinutes(1), CancellationToken.None);

        Assert.Equal(DefaultAlertRuleCatalog.All.Count, firstCount);
        Assert.Equal(firstCount, await db.AlertRules.CountAsync());
    }

    private sealed class NoopAuditWriter : IAuditWriter
    {
        public bool HasRecordedDenial => false;
        public bool HasStagedSuccess => false;

        public void Stage(AuditEventCommand command) { }

        public Task WriteImmediateAsync(AuditEventCommand command, CancellationToken ct = default) => Task.CompletedTask;
    }
}
