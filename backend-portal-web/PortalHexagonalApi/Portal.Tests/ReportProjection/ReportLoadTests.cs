using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;

using Portal.Adapters.AutoLab;
using Portal.Adapters.CompanyRecords;
using Portal.Adapters.LabResults;
using Portal.Adapters.PortalStore;
using Portal.Adapters.ReportDocuments;
using Portal.Application.LabResults;
using Portal.Application.LabResults.Exceptions;
using Portal.Application.LabResults.Ports.Outbound;
using Portal.Application.LabResults.UseCases;
using Portal.Application.Paging;
using Portal.Application.ReportDocuments;
using Portal.Application.ReportProjection;
using Portal.Application.ReportProjection.Exceptions;
using Portal.Application.ReportProjection.Ports.Outbound;
using Portal.Application.ReportProjection.UseCases;
using Portal.Application.Visibility;
using Portal.Domain.LabResults;
using Portal.Tests.AutoLab;
using Portal.Tests.Nameplate;
using Portal.Tests.ReportDocuments;

using Xunit;

namespace Portal.Tests.ReportProjection;

public sealed class ReportLoadTests : IDisposable
{
    private const string Red = "LACTEC-00001/2026";
    private const string Green = "LACTEC-00002/2026";
    private const string Unsigned = "LACTEC-00003/2026";
    private const string Foreign = "LACTEC-00009/2026";
    private const string Pcb = "LACTEC-00030/2026";
    private const string GasesAndPhysicalChemical = "LACTEC-00031/2026";
    private const string OnlyPcb = "LACTEC-00032/2026";

    private readonly AutoLabTestDatabase _autoLab = new();
    private readonly ProjectionTestStore _store = new();
    private readonly EquipmentRefreshQueue _queue = new();
    private readonly RecordedNotifier _notifier = new();
    private readonly MovableTime _time = new(new DateTimeOffset(2026, 11, 10, 12, 0, 0, TimeSpan.Zero));

    public ReportLoadTests()
    {
        _autoLab.AddTestRow("01/2026-001", "571289", TestCompanies.Energy, new DateTime(2026, 9, 20), Red);
        _autoLab.AddTestRow("02/2026-001", "TR-2", TestCompanies.Energy, new DateTime(2026, 9, 21), Green);
        _autoLab.AddTestRow("03/2026-001", "TR-3", TestCompanies.Energy, new DateTime(2026, 9, 22), Unsigned);
        _autoLab.AddTestRow("09/2026-001", "DX-1", TestCompanies.Distributor, new DateTime(2026, 9, 23), Foreign);

        _autoLab.AddReportIssue(
            Red,
            _autoLab.AddFile("vermelho.pdf", SyntheticReportPdf.Of("Descarga elétrica", null, gasFill: CellFill.Red)),
            published: new DateTime(2026, 9, 24));
        _autoLab.AddReportIssue(
            Green,
            _autoLab.AddFile("verde.pdf", SyntheticReportPdf.Of(
                "NORMAL", "NORMAL", gasFill: CellFill.Green, physicalChemicalFill: CellFill.Green)),
            published: new DateTime(2026, 9, 25));
        _autoLab.AddReportIssue(Unsigned, signedPdf: null, published: new DateTime(2026, 9, 26));
        _autoLab.AddReportIssue(
            Foreign,
            _autoLab.AddFile("alheio.pdf", SyntheticReportPdf.Of("Atenção", null, gasFill: CellFill.Yellow)),
            published: new DateTime(2026, 9, 27),
            company: TestCompanies.Distributor);

        _store.Activate(TestCompanies.EnergyCnpj);
    }

    public void Dispose()
    {
        _autoLab.Dispose();
        _store.Dispose();
    }

    [Fact]
    public async Task TheDailyRoundReadsOnlyTheActiveCompanyAndProjectsEveryEquipmentOfIt()
    {
        ReportLoadResult result = await DailyAsync();

        Assert.True(result.Success);
        Assert.Equal((2, 0, 3), (result.ReportsRead, result.ReportsUnreadable, result.EquipmentUpdated));
        Assert.Equal(2, FilesRead());

        List<ReportReadingRow> readings = _store.Readings();
        Assert.Equal([Red, Green], readings.Select(row => row.Identification));
        Assert.All(readings, row => Assert.Equal(TestCompanies.EnergyCnpj, row.Cnpj));
        Assert.All(readings, row => Assert.Equal("extraido", row.Outcome));
        Assert.All(readings, row => Assert.Equal(SignedReportFindings.ExtractorVersion, row.ExtractorVersion));
        Assert.Equal(["571289", "TR-2"], readings.Select(row => row.EquipmentKey));
        ReportSectionResultRow section = Assert.Single(readings[0].Sections);
        Assert.Equal(
            ("cromatografia", "Descarga elétrica", "nao-conforme"),
            (section.Section, section.ResultLabel, section.Conformity));
        Assert.Contains(SyntheticReportPdf.GasParagraph, section.Paragraphs, StringComparison.Ordinal);

        Assert.Equal(
            [("571289", "nao-conforme"), ("TR-2", "normal"), ("TR-3", "sem-laudo")],
            _store.Statuses().Select(row => (row.EquipmentKey, row.OverallStatus)));
        Assert.All(_store.Statuses(), row => Assert.Equal(TestCompanies.EnergyCnpj, row.Cnpj));

        LoadScopeRow scope = _store.ScopeOf(TestCompanies.EnergyCnpj);
        Assert.Equal(new DateTime(2026, 9, 25), scope.ProcessedUntilIssueDate);
        Assert.NotNull(scope.ProcessedUntilReportId);
        Assert.Equal(_time.GetUtcNow().UtcDateTime, scope.LastRunAt);
    }

    [Fact]
    public async Task AFileAlreadyReadIsNeverReadAgain()
    {
        await DailyAsync();

        ReportLoadResult again = await DailyAsync();

        Assert.Equal(0, again.ReportsRead);
        Assert.Equal(2, FilesRead());
        Assert.All(_store.Readings(), row => Assert.Equal(1, row.Attempts));
    }

    [Fact]
    public async Task TheNextRoundReadsOnlyWhatWasIssuedSinceTheLastOneWithOneDayOfSlack()
    {
        await DailyAsync();

        _autoLab.AddReportIssue(
            "LACTEC-00010/2026",
            _autoLab.AddFile("novo.pdf", SyntheticReportPdf.Of("NORMAL", null, gasFill: CellFill.Green)),
            published: new DateTime(2026, 9, 30));
        _autoLab.AddReportIssue(
            "LACTEC-00011/2026",
            _autoLab.AddFile("na-folga.pdf", SyntheticReportPdf.Of("NORMAL", null, gasFill: CellFill.Green)),
            published: new DateTime(2026, 9, 24, 6, 0, 0));
        _autoLab.AddReportIssue(
            "LACTEC-00012/2026",
            _autoLab.AddFile("antigo.pdf", SyntheticReportPdf.Of("NORMAL", null, gasFill: CellFill.Green)),
            published: new DateTime(2026, 9, 1));

        ReportLoadResult result = await DailyAsync();

        Assert.Equal(2, result.ReportsRead);
        Assert.Equal(
            [Red, Green, "LACTEC-00010/2026", "LACTEC-00011/2026"],
            _store.Readings().Select(row => row.Identification));
        Assert.Equal(new DateTime(2026, 9, 30), _store.ScopeOf(TestCompanies.EnergyCnpj).ProcessedUntilIssueDate);
    }

    [Fact]
    public async Task ACompanyActivatedLaterGetsItsWholeHistoryWhileTheOthersStayIncremental()
    {
        await DailyAsync();
        _store.Activate(TestCompanies.DistributorCnpj);

        ReportLoadResult result = await DailyAsync();

        Assert.Equal(1, result.ReportsRead);
        Assert.Equal(3, FilesRead());
        Assert.Equal(
            ("DX-1", "alerta", TestCompanies.DistributorCnpj),
            _store.Statuses().Where(row => row.EquipmentKey == "DX-1")
                .Select(row => (row.EquipmentKey, row.OverallStatus, row.Cnpj)).Single());
    }

    [Fact]
    public async Task TheFirstLoadSpreadsOverRoundsAndResumesWhereItStopped()
    {
        ReportLoadOptions oneAtATime = Options(maxPdfsPerRun: 1);

        ReportLoadResult first = await DailyAsync(oneAtATime);

        Assert.Equal(1, first.ReportsRead);
        Assert.Equal([("571289", "nao-conforme")], _store.Statuses().Select(row => (row.EquipmentKey, row.OverallStatus)));
        Assert.Equal(new DateTime(2026, 9, 24), _store.ScopeOf(TestCompanies.EnergyCnpj).ProcessedUntilIssueDate);

        ReportLoadResult second = await DailyAsync(oneAtATime);

        Assert.Equal(1, second.ReportsRead);
        Assert.Equal(2, FilesRead());
        Assert.Equal(
            [("571289", "nao-conforme"), ("TR-2", "normal"), ("TR-3", "sem-laudo")],
            _store.Statuses().Select(row => (row.EquipmentKey, row.OverallStatus)));
    }

    [Fact]
    public async Task TheReportsComeInBatchesAndEveryBatchIsFollowed()
    {
        ReportLoadResult result = await DailyAsync(Options(batchSize: 1));

        Assert.Equal(2, result.ReportsRead);
        Assert.Equal(3, _autoLab.Commands.Count(command =>
            command.Contains("\"PdfAssinado\" IS NOT NULL", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task APdfThatCannotBeReadDoesNotStopTheRoundAndIsTriedOnThreeDifferentDays()
    {
        _autoLab.AddReportIssue(
            "LACTEC-00020/2026",
            _autoLab.AddFile("corrompido.pdf", [.. "corrompido"u8]),
            published: new DateTime(2026, 9, 24, 12, 0, 0));

        ReportLoadResult first = await DailyAsync();

        Assert.True(first.Success);
        Assert.Equal((3, 1), (first.ReportsRead, first.ReportsUnreadable));
        Assert.Equal(("ilegivel", 1), Unreadable());
        Assert.Equal(2, _store.Readings().Count(row => row.Outcome == "extraido"));

        await DailyAsync();
        Assert.Equal(("ilegivel", 1), Unreadable());

        _time.Advance(TimeSpan.FromDays(1));
        await DailyAsync();
        Assert.Equal(("ilegivel", 2), Unreadable());

        _time.Advance(TimeSpan.FromDays(5));
        await DailyAsync();
        Assert.Equal(("ilegivel", 3), Unreadable());

        int filesRead = FilesRead();
        _time.Advance(TimeSpan.FromDays(1));
        ReportLoadResult afterTheLimit = await DailyAsync();

        Assert.Equal(0, afterTheLimit.ReportsRead);
        Assert.Equal(("ilegivel", 3), Unreadable());
        Assert.Equal(filesRead, FilesRead());
    }

    [Fact]
    public async Task TheRefreshOfOneEquipmentReadsItInsideTheScopeOfWhoAsked()
    {
        ReportLoadResult outside = await RefreshAsync(TestCompanies.ScopeOf(TestCompanies.Energy), "DX-1", "42");

        Assert.Equal((0, 0), (outside.ReportsRead, outside.EquipmentUpdated));
        Assert.Equal(0, FilesRead());
        Assert.Empty(_store.Statuses());
        Assert.Empty(_store.Readings());
        Assert.Equal(new RefreshedEquipment("DX-1", null, Failed: true, "42", ""), Assert.Single(_notifier.Refreshed));

        ReportLoadResult inside = await RefreshAsync(TestCompanies.ScopeOf(TestCompanies.Distributor), "DX-1", "77");

        Assert.Equal((1, 1), (inside.ReportsRead, inside.EquipmentUpdated));
        Assert.Equal(1, FilesRead());
        EquipmentStatusRow status = Assert.Single(_store.Statuses());
        Assert.Equal(
            ("DX-1", TestCompanies.DistributorCnpj, "alerta", "Atenção"),
            (status.EquipmentKey, status.Cnpj, status.OverallStatus, status.ChromatographyLabel));
        Assert.Equal(
            new RefreshedEquipment("DX-1", OverallStatus.Warning, Failed: false, "77", TestCompanies.DistributorCnpj),
            _notifier.Refreshed[1]);
        Assert.Empty(_notifier.Ended);
    }

    [Fact]
    public async Task TheNoticeCarriesTheStatusTheEquipmentHadBeforeAndTheOneItHasNow()
    {
        CompanyScope scope = TestCompanies.ScopeOf(TestCompanies.Energy);

        await RefreshAsync(scope, "TR-2", "42");

        EquipmentRefreshedNotice first = Assert.Single(_notifier.Notices);
        Assert.Null(first.Previous);
        Assert.Equal(OverallStatus.Normal, first.Status?.Overall);
        Assert.False(first.Failed);

        _autoLab.AddTestRow("04/2026-001", "TR-2", TestCompanies.Energy, new DateTime(2026, 10, 1), "LACTEC-00040/2026");
        _autoLab.AddReportIssue(
            "LACTEC-00040/2026",
            _autoLab.AddFile("piorou.pdf", SyntheticReportPdf.Of("Descarga elétrica", null, gasFill: CellFill.Red)),
            published: new DateTime(2026, 10, 2));

        await RefreshAsync(scope, "TR-2", "42");

        EquipmentRefreshedNotice changed = _notifier.Notices[1];
        Assert.Equal(OverallStatus.Normal, changed.Previous);
        Assert.Equal(OverallStatus.NonConforming, changed.Status?.Overall);
        Assert.Equal(new DateTime(2026, 10, 2), changed.Status?.LastReportDate);
        Assert.False(changed.Failed);

        await RefreshAsync(scope, "TR-2", "42");

        EquipmentRefreshedNotice same = _notifier.Notices[2];
        Assert.Equal(OverallStatus.NonConforming, same.Previous);
        Assert.Equal(OverallStatus.NonConforming, same.Status?.Overall);
    }

    [Fact]
    public async Task AFailedEquipmentIsToldWithoutAnyStatusBeforeOrNowAndKeepsWhatItHad()
    {
        CompanyScope scope = TestCompanies.ScopeOf(TestCompanies.Energy);

        await RefreshAsync(scope, "TR-2", "42");

        Load().RequestEquipment(scope, "TR-2", "42");
        await ServeAllAsync(failingAt: "TR-2");
        Load().RequestEquipment(scope, "571289", "42");
        await ServeAllAsync(failingAt: "571289");

        Assert.Equal(["TR-2", "TR-2", "571289"], _notifier.Notices.Select(notice => notice.EquipmentKey));
        Assert.All(_notifier.Notices.Skip(1), notice =>
        {
            Assert.True(notice.Failed);
            Assert.Null(notice.Previous);
            Assert.Null(notice.Status);
        });
        Assert.Equal(("TR-2", "normal"), _store.Statuses().Select(row => (row.EquipmentKey, row.OverallStatus)).Single());
    }

    [Fact]
    public async Task WhatAlreadyHadItsStatusWhenServedIsToldWithoutAnyChange()
    {
        CompanyScope scope = TestCompanies.ScopeOf(TestCompanies.Energy);

        await RefreshAsync(scope, "TR-2", "77");
        _store.ForgetStatuses(TestCompanies.EnergyCnpj);
        await Load().RequestVisibleAsync(scope, ["TR-2"], "42", CancellationToken.None);
        await _store.Store().SaveStatusesAsync(
            TestCompanies.EnergyCnpj,
            [_notifier.Notices[0].Status!],
            CancellationToken.None);
        await ServeAllAsync();

        Assert.Equal(1, FilesRead());
        Assert.Equal(
            [((OverallStatus?)null, OverallStatus.Normal), (OverallStatus.Normal, OverallStatus.Normal)],
            _notifier.Notices.Select(notice => (notice.Previous, notice.Status!.Overall)));
    }

    [Fact]
    public async Task AnEquipmentWithoutSignedReportIsProjectedAsWithoutReportByTheRefresh()
    {
        ReportLoadResult result = await RefreshAsync(TestCompanies.ScopeOf(TestCompanies.Energy), "TR-3", "42");

        Assert.Equal((0, 1), (result.ReportsRead, result.EquipmentUpdated));
        Assert.Equal(("TR-3", "sem-laudo"), _store.Statuses().Select(row => (row.EquipmentKey, row.OverallStatus)).Single());
        Assert.Equal(OverallStatus.NoReport, Assert.Single(_notifier.Refreshed).Overall);
    }

    [Fact]
    public async Task TheVisibleEquipmentIsServedOneByOneInsideTheScopeOfWhoAsked()
    {
        IReadOnlyList<string> pending = await Load().RequestVisibleAsync(
            TestCompanies.ScopeOf(TestCompanies.Energy), ["571289", " DX-1 ", "571289", " "], "42", CancellationToken.None);

        Assert.Equal(["571289", "DX-1"], pending);
        Assert.Equal(["571289", "DX-1"], _queue.Waiting);
        Assert.Equal(0, FilesRead());
        Assert.Empty(_notifier.Refreshed);

        List<ReportLoadResult> served = await ServeAllAsync();

        Assert.Equal(2, served.Count);
        Assert.Equal(1, FilesRead());
        Assert.Equal(
            [("571289", TestCompanies.EnergyCnpj, "nao-conforme")],
            _store.Statuses().Select(row => (row.EquipmentKey, row.Cnpj, row.OverallStatus)));
        Assert.Equal(
            [
                new RefreshedEquipment("571289", OverallStatus.NonConforming, Failed: false, "42", TestCompanies.EnergyCnpj),
                new RefreshedEquipment("DX-1", null, Failed: true, "42", "")
            ],
            _notifier.Refreshed);
        Assert.Empty(_notifier.Ended);
        Assert.False(_queue.IsOccupied);
    }

    [Fact]
    public async Task ARepeatedPageDoesNotRepeatTheWork()
    {
        CompanyScope scope = TestCompanies.ScopeOf(TestCompanies.Energy);

        await Load().RequestVisibleAsync(scope, ["571289", "TR-2"], "42", CancellationToken.None);
        IReadOnlyList<string> repeated = await Load().RequestVisibleAsync(
            scope, ["571289", "TR-2"], "77", CancellationToken.None);

        Assert.Equal(["571289", "TR-2"], repeated);
        Assert.Equal(["571289", "TR-2"], _queue.Waiting);

        List<ReportLoadResult> served = await ServeAllAsync();

        Assert.Equal(2, served.Count);
        Assert.Equal(2, served.Sum(result => result.ReportsRead));
        Assert.All(_notifier.Refreshed, refreshed => Assert.Equal("42,77", refreshed.UserKeys));

        Assert.Empty(await Load().RequestVisibleAsync(scope, ["571289", "TR-2"], "42", CancellationToken.None));
        Assert.Empty(_queue.Waiting);

        _queue.EnqueueFirst("42", scope, ["571289"], onlyIfMissing: true);
        int commands = _autoLab.Commands.Count;
        ReportLoadResult again = Assert.Single(await ServeAllAsync());

        Assert.Equal((0, 0), (again.ReportsRead, again.EquipmentUpdated));
        Assert.Equal(commands, _autoLab.Commands.Count);
        Assert.Equal(2, FilesRead());
        Assert.Equal(OverallStatus.NonConforming, _notifier.Refreshed[^1].Overall);
    }

    [Fact]
    public async Task TheGeneralRefreshFirstTakesOnlyTheKeysInTheOrderOfTheListAndThenReadsOneByOne()
    {
        CompanyScope scope = TestCompanies.ScopeOf(TestCompanies.Energy);

        RefreshProgress accepted = await Load().RequestAllAsync(scope, "42", CancellationToken.None);

        Assert.Equal(new RefreshProgress(true, 0, 3), accepted);
        Assert.Equal(["TR-3", "TR-2", "571289"], _queue.Waiting);
        Assert.Equal(0, FilesRead());
        Assert.Empty(_notifier.Refreshed);
        Assert.Equal(accepted, Load().ProgressOf("42"));
        Assert.Equal(RefreshProgress.Idle, Load().ProgressOf("77"));

        List<ReportLoadResult> served = await ServeAllAsync();

        Assert.Equal(3, served.Count);
        Assert.Equal(2, FilesRead());
        Assert.Equal(["TR-3", "TR-2", "571289"], _notifier.Refreshed.Select(refreshed => refreshed.EquipmentKey));
        Assert.All(_notifier.Refreshed, refreshed =>
            Assert.Equal((false, TestCompanies.EnergyCnpj), (refreshed.Failed, refreshed.Cnpjs)));
        Assert.Equal(
            [("42", new RefreshProgress(true, 1, 3)), ("42", new RefreshProgress(true, 2, 3))],
            _notifier.Progress);

        (string userKey, LoadFinishedNotice notice) = Assert.Single(_notifier.Ended);
        Assert.Equal("42", userKey);
        Assert.Equal(
            new LoadFinishedNotice("success", _time.GetUtcNow().UtcDateTime, 3, 3, 2),
            notice);
        Assert.Equal(RefreshProgress.Idle, Load().ProgressOf("42"));
        Assert.Equal(
            [("571289", "nao-conforme"), ("TR-2", "normal"), ("TR-3", "sem-laudo")],
            _store.Statuses().Select(row => (row.EquipmentKey, row.OverallStatus)));
    }

    [Fact]
    public async Task TheGeneralRefreshAsksOnlyForWhatHasNoStatusYetAndStartsNoRoundWhenNothingIsMissing()
    {
        CompanyScope scope = TestCompanies.ScopeOf(TestCompanies.Energy);

        await RefreshAsync(scope, "571289", "77");

        RefreshProgress accepted = await Load().RequestAllAsync(scope, "42", CancellationToken.None);

        Assert.Equal(new RefreshProgress(true, 0, 2), accepted);
        Assert.Equal(["TR-3", "TR-2"], _queue.Waiting);

        await ServeAllAsync();

        (string userKey, LoadFinishedNotice notice) = Assert.Single(_notifier.Ended);
        Assert.Equal(("42", "success", 2, 2), (userKey, notice.Status, notice.Done, notice.Total));

        int files = FilesRead();

        RefreshProgress nothing = await Load().RequestAllAsync(scope, "42", CancellationToken.None);

        Assert.Equal(RefreshProgress.Idle, nothing);
        Assert.Empty(_queue.Waiting);
        Assert.Equal(RefreshProgress.Idle, Load().ProgressOf("42"));
        Assert.Empty(await ServeAllAsync());
        Assert.Equal(files, FilesRead());
        Assert.Single(_notifier.Ended);
        Assert.Equal(3, _notifier.Refreshed.Count);
    }

    [Fact]
    public async Task WhatGotItsStatusWhileWaitingInTheGeneralRefreshIsNotAskedToTheSourceAgain()
    {
        CompanyScope scope = TestCompanies.ScopeOf(TestCompanies.Energy);

        EquipmentRefreshQueue another = new();

        await Load().RequestAllAsync(scope, "42", CancellationToken.None);
        Load(queue: another).RequestEquipment(scope, "TR-3", "77");
        Assert.NotNull(await Load(queue: another).ServeNextAsync(CancellationToken.None));

        int commands = _autoLab.Commands.Count;

        Assert.NotNull(await Load().ServeNextAsync(CancellationToken.None));

        Assert.Equal(commands, _autoLab.Commands.Count);
        Assert.Equal(
            new RefreshedEquipment("TR-3", OverallStatus.NoReport, Failed: false, "42", TestCompanies.EnergyCnpj),
            _notifier.Refreshed[^1]);
        Assert.Equal(new RefreshProgress(true, 1, 3), Load().ProgressOf("42"));
        Assert.Equal(["TR-2", "571289"], _queue.Waiting);
    }

    [Fact]
    public async Task AFullQueueRefusesWhoWouldGetNothingAndCountsOnlyWhatEntered()
    {
        CompanyScope scope = TestCompanies.ScopeOf(TestCompanies.Energy);
        EquipmentRefreshQueue small = new(capacity: 2);

        RefreshProgress partial = await Load(queue: small).RequestAllAsync(scope, "42", CancellationToken.None);

        Assert.Equal(new RefreshProgress(true, 0, 2), partial);
        Assert.Equal(["TR-3", "TR-2"], small.Waiting);
        Assert.Equal(partial, await Load(queue: small).RequestAllAsync(scope, "42", CancellationToken.None));

        await Assert.ThrowsAsync<EquipmentRefreshQueueFullException>(() => Load(queue: small)
            .RequestVisibleAsync(scope, ["571289"], "77", CancellationToken.None));
        Assert.Throws<EquipmentRefreshQueueFullException>(() => Load(queue: small)
            .RequestEquipment(scope, "571289", "77"));
        await Assert.ThrowsAsync<EquipmentRefreshQueueFullException>(() => Load(queue: small)
            .RequestAllAsync(TestCompanies.ScopeOf(TestCompanies.Distributor), "77", CancellationToken.None));

        Assert.Equal(["TR-2"], await Load(queue: small)
            .RequestVisibleAsync(scope, ["TR-2", "571289"], "77", CancellationToken.None));
        Assert.Equal(["TR-2", "TR-3"], small.Waiting);
        Assert.Equal(RefreshProgress.Idle, small.ProgressOf("77"));
        Assert.Equal(0, FilesRead());
    }

    [Fact]
    public async Task APageAskedInTheMiddleOfTheGeneralRefreshJumpsTheQueueWithoutInterruptingIt()
    {
        CompanyScope scope = TestCompanies.ScopeOf(TestCompanies.Energy);

        await Load().RequestAllAsync(scope, "42", CancellationToken.None);
        Assert.NotNull(await Load().ServeNextAsync(CancellationToken.None));

        IReadOnlyList<string> page = await Load().RequestVisibleAsync(
            scope, ["571289", "TR-3"], "42", CancellationToken.None);
        IReadOnlyList<string> ofAnother = await Load().RequestVisibleAsync(
            scope, ["571289"], "77", CancellationToken.None);

        Assert.Equal(["571289"], page);
        Assert.Equal(["571289"], ofAnother);
        Assert.Equal(["571289", "TR-2"], _queue.Waiting);
        Assert.Equal(new RefreshProgress(true, 1, 3), Load().ProgressOf("42"));
        Assert.Empty(_notifier.Ended);

        await ServeAllAsync();

        Assert.Equal(["TR-3", "571289", "TR-2"], _notifier.Refreshed.Select(refreshed => refreshed.EquipmentKey));
        Assert.Equal("42,77", _notifier.Refreshed[1].UserKeys);
        Assert.Equal(2, FilesRead());

        (string userKey, LoadFinishedNotice notice) = Assert.Single(_notifier.Ended);
        Assert.Equal(("42", "success", 3, 3), (userKey, notice.Status, notice.Done, notice.Total));
    }

    [Fact]
    public async Task TheGeneralRefreshStopsAtTheCeilingOfCompaniesAndOfEquipment()
    {
        CompanyScope both = TestCompanies.ScopeOf(TestCompanies.Energy, TestCompanies.Distributor);
        ReportLoadOptions oneCompany = Options();
        oneCompany.MaxCompaniesPerRefresh = 1;
        ReportLoadOptions twoEquipment = Options();
        twoEquipment.MaxEquipmentPerRefresh = 2;

        RefreshProgress ofTheFirstCompany = await Load(oneCompany).RequestAllAsync(both, "42", CancellationToken.None);

        Assert.Equal(TestCompanies.DistributorCnpj, both.Cnpjs[0]);
        Assert.Equal(new RefreshProgress(true, 0, 1), ofTheFirstCompany);
        Assert.Equal(["DX-1"], _queue.Waiting);

        RefreshProgress ofTheMostRecent = await Load(twoEquipment).RequestAllAsync(
            TestCompanies.ScopeOf(TestCompanies.Energy), "77", CancellationToken.None);

        Assert.Equal(new RefreshProgress(true, 0, 2), ofTheMostRecent);
        Assert.Equal(["DX-1", "TR-3", "TR-2"], _queue.Waiting);
        Assert.Equal(RefreshProgress.Idle, await Load().RequestAllAsync(CompanyScope.None, "42", CancellationToken.None));
    }

    [Fact]
    public async Task AnEquipmentThatFailsIsToldAsFailedAndTheQueueGoesOn()
    {
        CompanyScope scope = TestCompanies.ScopeOf(TestCompanies.Energy);

        await Load().RequestAllAsync(scope, "42", CancellationToken.None);

        List<ReportLoadResult> served = await ServeAllAsync(failingAt: "TR-2");

        Assert.Equal(3, served.Count);
        Assert.Equal([true, false, true], served.Select(result => result.Success));
        Assert.Equal(
            [("TR-3", false), ("TR-2", true), ("571289", false)],
            _notifier.Refreshed.Select(refreshed => (refreshed.EquipmentKey, refreshed.Failed)));
        Assert.Null(_notifier.Refreshed[1].Overall);
        Assert.Equal("42", _notifier.Refreshed[1].UserKeys);
        Assert.Equal(
            [("571289", "nao-conforme"), ("TR-3", "sem-laudo")],
            _store.Statuses().Select(row => (row.EquipmentKey, row.OverallStatus)));

        (string userKey, LoadFinishedNotice notice) = Assert.Single(_notifier.Ended);
        Assert.Equal(("42", "failure", 3, 3), (userKey, notice.Status, notice.Done, notice.Total));
        Assert.False(_queue.IsOccupied);
    }

    [Fact]
    public async Task OnlyOneEquipmentIsReadAtATimeAndWhoAsksForItMeanwhileOnlyBecomesInterested()
    {
        CompanyScope scope = TestCompanies.ScopeOf(TestCompanies.Energy);
        TaskCompletionSource reading = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        await Load().RequestVisibleAsync(scope, ["571289", "TR-2"], "42", CancellationToken.None);

        Task<ServedWork?> first = Load(labTests: inner => new HeldLabTests(inner, reading, release))
            .ServeNextAsync(CancellationToken.None);
        await reading.Task.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.True(_queue.IsOccupied);
        Assert.Null(await Load().ServeNextAsync(CancellationToken.None));
        Assert.Equal(["TR-2"], _queue.Waiting);

        Load().RequestEquipment(scope, "571289", "77");
        IReadOnlyList<string> repeated = await Load().RequestVisibleAsync(scope, ["571289"], "78", CancellationToken.None);

        Assert.Equal(["571289"], repeated);
        Assert.Equal(["TR-2"], _queue.Waiting);
        Assert.Empty(_notifier.Refreshed);

        release.SetResult();
        Assert.NotNull(await first.WaitAsync(TimeSpan.FromSeconds(20)));

        Assert.Equal(
            new RefreshedEquipment(
                "571289", OverallStatus.NonConforming, Failed: false, "42,77,78", TestCompanies.EnergyCnpj),
            Assert.Single(_notifier.Refreshed));
        Assert.False(_queue.IsOccupied);

        await ServeAllAsync();

        Assert.Equal(["571289", "TR-2"], _notifier.Refreshed.Select(refreshed => refreshed.EquipmentKey));
        Assert.Equal(2, FilesRead());
    }

    [Fact]
    public async Task TheDailyRoundGoesThroughTheSameQueueBehindWhatTheUsersAsked()
    {
        Task<ReportLoadResult> daily = Load().RunDailyAsync(CancellationToken.None);
        await Load().RequestVisibleAsync(
            TestCompanies.ScopeOf(TestCompanies.Distributor), ["DX-1"], "42", CancellationToken.None);

        ServedWork? first = await Load().ServeNextAsync(CancellationToken.None);

        Assert.False(first?.Daily);
        Assert.False(daily.IsCompleted);
        Assert.Equal("DX-1", Assert.Single(_notifier.Refreshed).EquipmentKey);

        ServedWork? second = await Load().ServeNextAsync(CancellationToken.None);

        Assert.True(second?.Daily);
        Assert.Equal(2, (await daily).ReportsRead);
        Assert.Same(second?.Result, await daily);
        Assert.Null(await Load().ServeNextAsync(CancellationToken.None));
        Assert.Equal(3, FilesRead());
    }

    [Fact]
    public async Task TheDailyRoundNeverReadsInParallelAndLetsAPagePassBetweenTwoPdfs()
    {
        CompanyScope scope = TestCompanies.ScopeOf(TestCompanies.Distributor);
        TaskCompletionSource reading = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<ReportLoadResult> daily = Load().RunDailyAsync(CancellationToken.None);
        bool? dailyWasOverWhenThePageWasServed = null;

        _notifier.OnRefreshed = _ => dailyWasOverWhenThePageWasServed ??= daily.IsCompleted;

        Task<ServedWork?> consumer = Load(source: inner => new HeldSignedReports(inner, reading, release))
            .ServeNextAsync(CancellationToken.None);
        await reading.Task.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.True(_queue.IsOccupied);

        await Load().RequestVisibleAsync(scope, ["DX-1"], "42", CancellationToken.None);

        Assert.Null(await Load().ServeNextAsync(CancellationToken.None));
        Assert.Equal(["DX-1"], _queue.Waiting);
        Assert.Empty(_notifier.Refreshed);

        release.SetResult();
        ServedWork? served = await consumer.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.True(served?.Daily);
        Assert.Equal(2, (await daily).ReportsRead);
        Assert.Equal("DX-1", Assert.Single(_notifier.Refreshed).EquipmentKey);
        Assert.False(dailyWasOverWhenThePageWasServed);
        Assert.Empty(_queue.Waiting);
        Assert.Equal(3, FilesRead());
        Assert.Contains(_store.Statuses(), row => row.EquipmentKey == "DX-1" && row.OverallStatus == "alerta");
    }

    [Fact]
    public async Task ACancelledConsumerFreesTheSlotAndTellsWhoWasWaitingThatTheEquipmentFailed()
    {
        CompanyScope scope = TestCompanies.ScopeOf(TestCompanies.Energy);
        using CancellationTokenSource stopping = new();

        await Load().RequestAllAsync(scope, "42", CancellationToken.None);
        Task<ReportLoadResult> daily = Load().RunDailyAsync(CancellationToken.None);
        await stopping.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Load().ServeNextAsync(stopping.Token));

        Assert.False(_queue.IsOccupied);
        Assert.Equal(new RefreshedEquipment("TR-3", null, Failed: true, "42", ""), Assert.Single(_notifier.Refreshed));
        Assert.Equal(["TR-2", "571289"], _queue.Waiting);
        Assert.Equal(0, FilesRead());

        await ServeAllAsync();
        await daily;

        Assert.Equal("failure", Assert.Single(_notifier.Ended).Notice.Status);
    }

    [Fact]
    public async Task ADailyRoundCancelledInTheMiddleCancelsWhoWasWaitingForIt()
    {
        Task<ReportLoadResult> daily = Load().RunDailyAsync(CancellationToken.None);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Load().ServeNextAsync(new CancellationToken(canceled: true)));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => daily);
        Assert.False(_queue.IsOccupied);
        Assert.Null(await Load().ServeNextAsync(CancellationToken.None));
    }

    [Fact]
    public async Task TheStartupRoundIsDueWhenACompanyNeverRanOrTodayWasMissed()
    {
        DateTime today = new(2026, 11, 10, 3, 0, 0, DateTimeKind.Utc);
        ReportLoad load = Load();

        Assert.True(await load.IsDueAtStartupAsync(today, pastTheDailyTime: false, CancellationToken.None));

        await _store.Store().SaveRunAsync(TestCompanies.EnergyCnpj, today.AddHours(-10), CancellationToken.None);

        Assert.False(await load.IsDueAtStartupAsync(today, pastTheDailyTime: false, CancellationToken.None));
        Assert.True(await load.IsDueAtStartupAsync(today, pastTheDailyTime: true, CancellationToken.None));

        await _store.Store().SaveRunAsync(TestCompanies.EnergyCnpj, today.AddHours(4), CancellationToken.None);

        Assert.False(await load.IsDueAtStartupAsync(today, pastTheDailyTime: true, CancellationToken.None));
    }

    [Fact]
    public async Task TheCompaniesOfAClientWhoOpensTheEquipmentEnterTheDailyLoad()
    {
        using ProjectionTestStore empty = new();
        CompanyScope scope = TestCompanies.ScopeOf(TestCompanies.Energy);

        Assert.False(await Load(store: empty).IsDueAtStartupAsync(
            DateTime.UtcNow, pastTheDailyTime: true, CancellationToken.None));

        await Load(store: empty).RequestVisibleAsync(scope, ["TR-2"], "42", CancellationToken.None);

        Assert.Equal(
            [TestCompanies.EnergyCnpj],
            (await empty.Store().GetActiveScopesAsync(CancellationToken.None)).Select(enrolled => enrolled.Cnpj));
        Assert.True(await Load(store: empty).IsDueAtStartupAsync(
            DateTime.UtcNow, pastTheDailyTime: true, CancellationToken.None));
    }

    [Fact]
    public async Task TheGeneralRefreshAlsoEnrollsTheCompaniesInTheDailyLoad()
    {
        using ProjectionTestStore empty = new();

        await Load(store: empty).RequestAllAsync(
            TestCompanies.ScopeOf(TestCompanies.Energy), "42", CancellationToken.None);

        Assert.Equal(
            [TestCompanies.EnergyCnpj],
            (await empty.Store().GetActiveScopesAsync(CancellationToken.None)).Select(enrolled => enrolled.Cnpj));
    }

    [Fact]
    public async Task WithoutAnyActiveCompanyNothingIsDueAndNothingIsRead()
    {
        using ProjectionTestStore empty = new();
        ReportLoad load = Load(store: empty);

        Assert.False(await load.IsDueAtStartupAsync(DateTime.UtcNow, pastTheDailyTime: true, CancellationToken.None));

        ReportLoadResult result = await DailyAsync(store: empty);

        Assert.Equal(0, result.ReportsRead);
        Assert.Empty(_autoLab.Commands);
    }

    [Fact]
    public async Task TheIndicatorsScreenReadsThePdfOnceAndThenTheLocalProjection()
    {
        SampleHealthIndicators? first = await Consultation().GetHealthIndicatorsAsync(
            new HealthIndicatorsQuery(TestCompanies.ScopeOf(TestCompanies.Energy), "571289", null),
            CancellationToken.None);

        Assert.Equal(Conformity.NonConforming, first?.GasConformity);
        Assert.Equal(1, FilesRead());
        Assert.Equal(("571289", "nao-conforme"), _store.Statuses().Select(row => (row.EquipmentKey, row.OverallStatus)).Single());

        SampleHealthIndicators? second = await Consultation().GetHealthIndicatorsAsync(
            new HealthIndicatorsQuery(TestCompanies.ScopeOf(TestCompanies.Energy), "571289", null),
            CancellationToken.None);

        Assert.Equal(1, FilesRead());
        Assert.Equal(Conformity.NonConforming, second?.GasConformity);
        Assert.Equal("Descarga elétrica", second?.GasResult);
        Assert.Equal([SyntheticReportPdf.GasParagraph, SyntheticReportPdf.NewAnalysis], second?.GasReports[0].Paragraphs);
    }

    [Fact]
    public async Task TheDailyRoundReadsEveryReportOfAProtocolAndTheOneWithSectionsDecidesTheStatus()
    {
        AddSwitchWithTwoReportsOnOneProtocol();

        ReportLoadResult result = await DailyAsync();

        Assert.True(result.Success);
        Assert.Equal(
            [(Pcb, "sem-secoes", "CM-1"), (GasesAndPhysicalChemical, "extraido", "CM-1")],
            _store.Readings()
                .Where(row => row.EquipmentKey == "CM-1")
                .Select(row => (row.Identification, row.Outcome, row.EquipmentKey!)));

        EquipmentStatusRow status = _store.Statuses().Single(row => row.EquipmentKey == "CM-1");
        Assert.Equal(
            ("alerta", "NORMAL", "normal", "Atenção", "alerta"),
            (status.OverallStatus, status.ChromatographyLabel, status.ChromatographyConformity,
                status.PhysicalChemicalLabel, status.PhysicalChemicalConformity));
        Assert.Equal(new DateTime(2026, 11, 20), status.LastReportDate);
        Assert.Equal((GasesAndPhysicalChemical, 1), (status.Identification, status.ReportCount));
    }

    [Fact]
    public async Task TheRefreshOfOneEquipmentReadsEveryReportOfItsProtocols()
    {
        AddSwitchWithTwoReportsOnOneProtocol();

        ReportLoadResult result = await RefreshAsync(TestCompanies.ScopeOf(TestCompanies.Energy), "CM-1", "42");

        Assert.Equal((2, 0, 1), (result.ReportsRead, result.ReportsUnreadable, result.EquipmentUpdated));
        Assert.Equal(
            [(Pcb, "sem-secoes"), (GasesAndPhysicalChemical, "extraido")],
            _store.Readings().Select(row => (row.Identification, row.Outcome)));
        Assert.Equal(
            ("CM-1", "alerta", GasesAndPhysicalChemical),
            _store.Statuses().Select(row => (row.EquipmentKey, row.OverallStatus, row.Identification)).Single());

        int filesRead = FilesRead();
        ReportLoadResult again = await RefreshAsync(TestCompanies.ScopeOf(TestCompanies.Energy), "CM-1", "42");

        Assert.Equal(0, again.ReportsRead);
        Assert.Equal(filesRead, FilesRead());
    }

    [Fact]
    public async Task AnEquipmentWhoseOnlyReportHasNoSectionsIsWithoutReportAndTheReadingIsKept()
    {
        _autoLab.AddTestRow(
            "06/2026-001", "PC-1", TestCompanies.Energy, new DateTime(2026, 11, 12), OnlyPcb,
            name: "Determinação de PCB", result: "2", issued: new DateTime(2026, 11, 12));
        _autoLab.AddReportIssue(
            OnlyPcb,
            _autoLab.AddFile("so-pcb.pdf", SyntheticReportPdf.Of(null, null)),
            published: new DateTime(2026, 11, 12));

        ReportLoadResult manual = await RefreshAsync(TestCompanies.ScopeOf(TestCompanies.Energy), "PC-1", "42");

        Assert.Equal((1, 0, 1), (manual.ReportsRead, manual.ReportsUnreadable, manual.EquipmentUpdated));
        Assert.Equal((OnlyPcb, "sem-secoes"), _store.Readings().Select(row => (row.Identification, row.Outcome)).Single());
        EquipmentStatusRow afterTheRefresh = _store.Statuses().Single();
        Assert.Equal(("PC-1", "sem-laudo"), (afterTheRefresh.EquipmentKey, afterTheRefresh.OverallStatus));
        Assert.Null(afterTheRefresh.LastReportDate);

        int filesRead = FilesRead();
        await DailyAsync();

        Assert.Equal(filesRead + 2, FilesRead());
        Assert.Equal("sem-laudo", _store.Statuses().Single(row => row.EquipmentKey == "PC-1").OverallStatus);
    }

    [Fact]
    public async Task TheIndicatorsShowTheReportWithSectionsOfAProtocolThatAlsoHasOneWithout()
    {
        AddSwitchWithTwoReportsOnOneProtocol();

        SampleHealthIndicators? indicators = await Consultation().GetHealthIndicatorsAsync(
            new HealthIndicatorsQuery(TestCompanies.ScopeOf(TestCompanies.Energy), "CM-1", "05/2026-001"),
            CancellationToken.None);

        Assert.NotNull(indicators);
        Assert.Equal(GasesAndPhysicalChemical, indicators.Identification);
        Assert.Equal(GasesAndPhysicalChemical, Assert.Single(indicators.GasReports).Identification);
        Assert.Equal(GasesAndPhysicalChemical, Assert.Single(indicators.PhysicalChemicalReports).Identification);
        Assert.Equal(("NORMAL", Conformity.Normal), (indicators.GasResult, indicators.GasConformity));
        Assert.Equal(
            ("Atenção", Conformity.Warning),
            (indicators.PhysicalChemicalResult, indicators.PhysicalChemicalConformity));
        Assert.Equal(new DateTime(2026, 11, 20), indicators.GasReports[0].Date);
        Assert.Equal(2, FilesRead());
        Assert.Equal(
            [(Pcb, "sem-secoes"), (GasesAndPhysicalChemical, "extraido")],
            _store.Readings().Select(row => (row.Identification, row.Outcome)));
        Assert.Equal(("CM-1", "alerta"), _store.Statuses().Select(row => (row.EquipmentKey, row.OverallStatus)).Single());
    }

    private void AddSwitchWithTwoReportsOnOneProtocol()
    {
        _autoLab.AddTestRow(
            "05/2026-001", "CM-1", TestCompanies.Energy, new DateTime(2026, 11, 12), Pcb,
            name: "Determinação de PCB", result: "2", issued: new DateTime(2026, 11, 12));
        _autoLab.AddTestRow(
            "05/2026-001", "CM-1", TestCompanies.Energy, new DateTime(2026, 11, 9), GasesAndPhysicalChemical,
            issued: new DateTime(2026, 11, 20));
        _autoLab.AddTestRow(
            "05/2026-001", "CM-1", TestCompanies.Energy, new DateTime(2026, 11, 9), GasesAndPhysicalChemical,
            name: "Rigidez Dielétrica - Calota (kV)", result: "48", issued: new DateTime(2026, 11, 20));

        _autoLab.AddReportIssue(
            Pcb,
            _autoLab.AddFile("pcb.pdf", SyntheticReportPdf.Of(null, null)),
            published: new DateTime(2026, 11, 12));
        _autoLab.AddReportIssue(
            GasesAndPhysicalChemical,
            _autoLab.AddFile("gases-e-fisico-quimica.pdf", SyntheticReportPdf.Of(
                "NORMAL", "Atenção", gasFill: CellFill.Green, physicalChemicalFill: CellFill.Yellow)),
            published: new DateTime(2026, 11, 20));
    }

    private (string Outcome, int Attempts) Unreadable()
    {
        ReportReadingRow row = _store.Readings().Single(reading => reading.Identification == "LACTEC-00020/2026");

        return (row.Outcome, row.Attempts);
    }

    private int FilesRead()
    {
        return _autoLab.Commands.Count(command => command.Contains("\"Content\"", StringComparison.Ordinal));
    }

    private static ReportLoadOptions Options(int maxPdfsPerRun = 2000, int batchSize = 100)
    {
        return new ReportLoadOptions
        {
            PauseBetweenPdfsMilliseconds = 0,
            MaxPdfsPerRun = maxPdfsPerRun,
            BatchSize = batchSize
        };
    }

    private async Task<ReportLoadResult> DailyAsync(ReportLoadOptions? options = null, ProjectionTestStore? store = null)
    {
        Task<ReportLoadResult> daily = Load(options, store).RunDailyAsync(CancellationToken.None);

        await ServeAllAsync(options, store);

        return await daily;
    }

    private async Task<ReportLoadResult> RefreshAsync(CompanyScope scope, string equipmentKey, string userKey)
    {
        Assert.Equal([equipmentKey], Load().RequestEquipment(scope, equipmentKey, userKey));

        return Assert.Single(await ServeAllAsync());
    }

    private async Task<List<ReportLoadResult>> ServeAllAsync(
        ReportLoadOptions? options = null,
        ProjectionTestStore? store = null,
        string? failingAt = null)
    {
        List<ReportLoadResult> served = [];

        while (await Load(options, store, failingAt is null ? null : inner => new FailingLabTests(inner, failingAt))
            .ServeNextAsync(CancellationToken.None) is ServedWork work)
        {
            served.Add(work.Result);
        }

        return served;
    }

    private ReportLoad Load(
        ReportLoadOptions? options = null,
        ProjectionTestStore? store = null,
        Func<ILabTestRepository, ILabTestRepository>? labTests = null,
        Func<ISignedReportSource, ISignedReportSource>? source = null,
        EquipmentRefreshQueue? queue = null)
    {
        AutoLabDbContext context = _autoLab.NewContext();
        AutoLabQueryLimits limits = new();
        AutoLabCompanyRecordsSource records = _autoLab.CompanyRecords(context, limits);
        SqlServerReportProjectionStore projection = (store ?? _store).Store();
        AutoLabSignedReportSource signed = new(context, records, limits);
        AutoLabLabTestRepository tests = new(context, records, limits);

        return new ReportLoad(
            queue ?? _queue,
            projection,
            source is null ? signed : source(signed),
            labTests is null ? tests : labTests(tests),
            new InMemoryEquipmentNameplateRepository(),
            new EquipmentProjection(projection, Issues(context, records, limits), _time),
            _notifier,
            options ?? Options(),
            _time);
    }

    private sealed class FailingLabTests(ILabTestRepository inner, string failingKey) : ILabTestRepository
    {
        public Task<Page<SampleAnalysis>> GetAnalysesAsync(
            CompanyScope scope, EquipmentSearch? search, PageRequest equipmentPage, CancellationToken cancellationToken) =>
            inner.GetAnalysesAsync(scope, search, equipmentPage, cancellationToken);

        public Task<IReadOnlyList<string>> GetEquipmentKeysAsync(
            CompanyScope scope, int top, CancellationToken cancellationToken) =>
            inner.GetEquipmentKeysAsync(scope, top, cancellationToken);

        public Task<Page<SampleAnalysis>> GetAnalysesOfEquipmentAsync(
            CompanyScope scope, string equipmentKey, PageRequest reportPage, CancellationToken cancellationToken) =>
            equipmentKey == failingKey
                ? throw new LabTestSourceUnavailableException("A consulta ao banco do AutoLAB falhou.")
                : inner.GetAnalysesOfEquipmentAsync(scope, equipmentKey, reportPage, cancellationToken);

        public Task<SampleAnalysis?> GetAnalysisByProtocolAsync(
            CompanyScope scope, string protocoloLactec, CancellationToken cancellationToken) =>
            inner.GetAnalysisByProtocolAsync(scope, protocoloLactec, cancellationToken);

        public Task<IReadOnlyList<ProtocolReport>> GetReportsOfProtocolsAsync(
            CompanyScope scope, IReadOnlyCollection<string> protocols, CancellationToken cancellationToken) =>
            inner.GetReportsOfProtocolsAsync(scope, protocols, cancellationToken);
    }

    private sealed class HeldLabTests(
        ILabTestRepository inner,
        TaskCompletionSource reading,
        TaskCompletionSource release) : ILabTestRepository
    {
        public Task<Page<SampleAnalysis>> GetAnalysesAsync(
            CompanyScope scope, EquipmentSearch? search, PageRequest equipmentPage, CancellationToken cancellationToken) =>
            inner.GetAnalysesAsync(scope, search, equipmentPage, cancellationToken);

        public Task<IReadOnlyList<string>> GetEquipmentKeysAsync(
            CompanyScope scope, int top, CancellationToken cancellationToken) =>
            inner.GetEquipmentKeysAsync(scope, top, cancellationToken);

        public async Task<Page<SampleAnalysis>> GetAnalysesOfEquipmentAsync(
            CompanyScope scope, string equipmentKey, PageRequest reportPage, CancellationToken cancellationToken)
        {
            reading.TrySetResult();
            await release.Task;

            return await inner.GetAnalysesOfEquipmentAsync(scope, equipmentKey, reportPage, cancellationToken);
        }

        public Task<SampleAnalysis?> GetAnalysisByProtocolAsync(
            CompanyScope scope, string protocoloLactec, CancellationToken cancellationToken) =>
            inner.GetAnalysisByProtocolAsync(scope, protocoloLactec, cancellationToken);

        public Task<IReadOnlyList<ProtocolReport>> GetReportsOfProtocolsAsync(
            CompanyScope scope, IReadOnlyCollection<string> protocols, CancellationToken cancellationToken) =>
            inner.GetReportsOfProtocolsAsync(scope, protocols, cancellationToken);
    }

    private sealed class HeldSignedReports(
        ISignedReportSource inner,
        TaskCompletionSource reading,
        TaskCompletionSource release) : ISignedReportSource
    {
        public Task<IReadOnlyList<SignedReportPointer>> NextSignedReportsAsync(
            string cnpj, DateTime? fromIssueDate, SignedReportCursor? after, int top, CancellationToken cancellationToken) =>
            inner.NextSignedReportsAsync(cnpj, fromIssueDate, after, top, cancellationToken);

        public Task<IReadOnlyList<CompanyProtocol>> GetProtocolsOfCompanyAsync(
            string cnpj, CancellationToken cancellationToken) =>
            inner.GetProtocolsOfCompanyAsync(cnpj, cancellationToken);

        public async Task<SignedReportFindings> ReadAsync(Guid signedFileId, CancellationToken cancellationToken)
        {
            reading.TrySetResult();
            await release.Task;

            return await inner.ReadAsync(signedFileId, cancellationToken);
        }
    }

    private LabResultsConsultation Consultation()
    {
        AutoLabDbContext context = _autoLab.NewContext();
        AutoLabQueryLimits limits = new();
        AutoLabCompanyRecordsSource records = _autoLab.CompanyRecords(context, limits);
        AutoLabReportIssueRepository issues = Issues(context, records, limits);

        return new LabResultsConsultation(
            new AutoLabLabTestRepository(context, records, limits),
            new InMemoryEquipmentNameplateRepository(),
            issues,
            new EquipmentProjection(_store.Store(), issues, _time));
    }

    private static AutoLabReportIssueRepository Issues(
        AutoLabDbContext context,
        AutoLabCompanyRecordsSource records,
        AutoLabQueryLimits limits)
    {
        return new AutoLabReportIssueRepository(
            context, records, limits, new MemoryCache(new MemoryCacheOptions()),
            NullLogger<AutoLabReportIssueRepository>.Instance);
    }
}
