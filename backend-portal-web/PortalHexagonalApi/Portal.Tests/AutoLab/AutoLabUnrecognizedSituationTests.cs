using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

using Portal.Adapters.ReportDocuments;
using Portal.Application.Paging;
using Portal.Application.ReportDocuments;
using Portal.Domain.Reports;

using Xunit;

namespace Portal.Tests.AutoLab;

public sealed class AutoLabUnrecognizedSituationTests : IDisposable
{
    private readonly AutoLabTestDatabase _database = new();

    public void Dispose()
    {
        _database.Dispose();
    }

    [Fact]
    public async Task AnUnknownSituationIsListedAsUnrecognizedAndWarnedOnceWithTheReportId()
    {
        Guid first = _database.AddReportIssue(
            "LACTEC-1/2026", null, published: new DateTime(2026, 6, 2), listed: true, situation: "Cancelado");
        _database.AddReportIssue(
            "LACTEC-2/2026", null, published: new DateTime(2026, 6, 1), listed: true, situation: " cancelado ");
        _database.AddReportIssue(
            "LACTEC-3/2026", null, published: new DateTime(2026, 5, 1), listed: true);

        using MemoryCache findings = new(new MemoryCacheOptions());
        WarningsLogger logger = new();

        Page<LabReport> listed = await _database.ReportIssues(findings: findings, logger: logger).ListReportsAsync(
            TestCompanies.ScopeOf(TestCompanies.Energy), null, null, PageRequest.First, CancellationToken.None);
        await _database.ReportIssues(findings: findings, logger: logger).ListReportsAsync(
            TestCompanies.ScopeOf(TestCompanies.Energy), null, null, PageRequest.First, CancellationToken.None);

        Assert.Equal(
            [ReportSituation.Unrecognized, ReportSituation.Unrecognized, ReportSituation.Published],
            listed.Items.Select(report => report.Situation));
        string warning = Assert.Single(logger.Warnings);
        Assert.Contains("Cancelado", warning, StringComparison.Ordinal);
        Assert.Contains(first.ToString(), warning, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class WarningsLogger : ILogger<AutoLabReportIssueRepository>
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning) Warnings.Add(formatter(state, exception));
        }
    }
}
