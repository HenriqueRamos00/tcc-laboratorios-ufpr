using Portal.Application.LabResults;
using Portal.Application.LabResults.Exceptions;
using Portal.Application.LabResults.Ports.Outbound;
using Portal.Application.LabResults.UseCases;
using Portal.Application.Nameplate;
using Portal.Application.Nameplate.Exceptions;
using Portal.Application.Paging;
using Portal.Application.ReportDocuments;
using Portal.Application.ReportDocuments.Exceptions;
using Portal.Application.ReportProjection.Exceptions;
using Portal.Application.ReportProjection.Ports.Inbound;
using Portal.Application.ReportProjection.Ports.Outbound;
using Portal.Application.Visibility;
using Portal.Domain.LabResults;
using Portal.Domain.Nameplate;

namespace Portal.Application.ReportProjection.UseCases;

public sealed class ReportLoad : IReportLoad
{
    private const string NotProjected = "A projeção local dos laudos não pôde ser gravada.";
    private const string Interrupted = "A atualização foi interrompida pela parada da API.";

    private static readonly PageRequest MostRecentAnalyses = new(1, LabResultsConsultation.MaxAnalysesPerEquipment);

    private readonly EquipmentRefreshQueue _queue;
    private readonly IReportProjectionStore _store;
    private readonly ISignedReportSource _source;
    private readonly ILabTestRepository _labTests;
    private readonly IEquipmentNameplateRepository _nameplates;
    private readonly EquipmentProjection _projection;
    private readonly IEquipmentRefreshNotifier _notifier;
    private readonly ReportLoadOptions _options;
    private readonly TimeProvider _time;

    public ReportLoad(
        EquipmentRefreshQueue queue,
        IReportProjectionStore store,
        ISignedReportSource source,
        ILabTestRepository labTests,
        IEquipmentNameplateRepository nameplates,
        EquipmentProjection projection,
        IEquipmentRefreshNotifier notifier,
        ReportLoadOptions options,
        TimeProvider time)
    {
        _queue = queue;
        _store = store;
        _source = source;
        _labTests = labTests;
        _nameplates = nameplates;
        _projection = projection;
        _notifier = notifier;
        _options = options;
        _time = time;
    }

    public bool IsAvailable => _store.IsConnected;

    public async Task<bool> IsDueAtStartupAsync(
        DateTime startOfTodayUtc,
        bool pastTheDailyTime,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<LoadScope> scopes = await _store.GetActiveScopesAsync(cancellationToken);

        if (scopes.Count == 0) return false;

        if (scopes.Any(scope => scope.LastRunAt is null)) return true;

        return pastTheDailyTime && !scopes.Any(scope => scope.LastRunAt >= startOfTodayUtc);
    }

    public Task<ReportLoadResult> RunDailyAsync(CancellationToken cancellationToken)
    {
        return _queue.EnqueueDaily().WaitAsync(cancellationToken);
    }

    public IReadOnlyList<string> RequestEquipment(CompanyScope scope, string equipmentKey, string userKey)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(equipmentKey);

        if (scope.IsEmpty || string.IsNullOrWhiteSpace(userKey)) return [];

        string[] asked = [equipmentKey.Trim()];

        return Accepted(asked, _queue.EnqueueFirst(userKey, scope, asked, onlyIfMissing: false));
    }

    public async Task<IReadOnlyList<string>> RequestVisibleAsync(
        CompanyScope scope,
        IReadOnlyCollection<string> equipmentKeys,
        string userKey,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(equipmentKeys);

        string[] wanted = [.. equipmentKeys
            .Where(key => !string.IsNullOrWhiteSpace(key))
            .Select(key => key.Trim())
            .Distinct(StringComparer.Ordinal)];

        if (scope.IsEmpty || wanted.Length == 0 || string.IsNullOrWhiteSpace(userKey)) return [];

        await EnrollInDailyLoadAsync(scope, cancellationToken);

        HashSet<string> known = await KnownKeysAsync(scope, wanted, cancellationToken);

        string[] missing = [.. wanted.Where(key => !known.Contains(key))];

        return Accepted(missing, _queue.EnqueueFirst(userKey, scope, missing, onlyIfMissing: true));
    }

    public async Task<RefreshProgress> RequestAllAsync(
        CompanyScope scope,
        string userKey,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);

        if (scope.IsEmpty || string.IsNullOrWhiteSpace(userKey)) return RefreshProgress.Idle;

        await EnrollInDailyLoadAsync(scope, cancellationToken);

        IReadOnlyList<string> equipmentKeys = await _labTests.GetEquipmentKeysAsync(
            CompanyScope.OfCnpjs(scope.Cnpjs.Take(_options.MaxCompaniesPerRefresh)),
            _options.MaxEquipmentPerRefresh,
            cancellationToken);

        if (equipmentKeys.Count == 0) return _queue.ProgressOf(userKey);

        HashSet<string> known = await KnownKeysAsync(scope, equipmentKeys, cancellationToken);

        GeneralEnqueue enqueued = _queue.EnqueueLast(
            userKey, scope, [.. equipmentKeys.Where(key => !known.Contains(key))]);

        if (enqueued.Rejected > 0 && enqueued.Accepted == 0 && !enqueued.Progress.Running)
            throw new EquipmentRefreshQueueFullException();

        return enqueued.Progress;
    }

    public RefreshProgress ProgressOf(string userKey)
    {
        return string.IsNullOrWhiteSpace(userKey) ? RefreshProgress.Idle : _queue.ProgressOf(userKey);
    }

    public async Task<ServedWork?> ServeNextAsync(CancellationToken cancellationToken)
    {
        if (!_queue.TryOccupy()) return null;

        try
        {
            if (_queue.TryTakeEquipment(out TakenEquipment? taken))
                return new ServedWork(await ServeEquipmentAsync(taken, cancellationToken), Daily: false);

            if (_queue.TryTakeDaily(out TaskCompletionSource<ReportLoadResult>? daily))
                return new ServedWork(await ServeDailyAsync(daily, cancellationToken), Daily: true);

            return null;
        }
        finally
        {
            _queue.Leave();
        }
    }

    private static IReadOnlyList<string> Accepted(IReadOnlyList<string> wanted, IReadOnlyList<string> accepted)
    {
        if (wanted.Count > 0 && accepted.Count == 0) throw new EquipmentRefreshQueueFullException();

        return accepted;
    }

    private async Task EnrollInDailyLoadAsync(CompanyScope scope, CancellationToken cancellationToken)
    {
        try
        {
            await _store.EnrollInDailyLoadAsync(scope.Cnpjs, cancellationToken);
        }
        catch (ReportProjectionUnavailableException)
        {
        }
    }

    private async Task<HashSet<string>> KnownKeysAsync(
        CompanyScope scope,
        IReadOnlyCollection<string> equipmentKeys,
        CancellationToken cancellationToken)
    {
        try
        {
            return (await _store.GetStatusesAsync(scope.Cnpjs, equipmentKeys, cancellationToken))
                .Select(status => status.Equipment.EquipmentKey)
                .ToHashSet(StringComparer.Ordinal);
        }
        catch (ReportProjectionUnavailableException)
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }
    }

    private async Task<ReportLoadResult> ServeDailyAsync(
        TaskCompletionSource<ReportLoadResult> daily,
        CancellationToken cancellationToken)
    {
        Tally tally = new();

        try
        {
            await LoadActiveCompaniesAsync(tally, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            daily.TrySetCanceled(cancellationToken);
            throw;
        }
        catch (Exception failure)
        {
            daily.TrySetException(failure);
            tally.Problems.Add(failure.Message);

            return tally.ToResult();
        }

        ReportLoadResult result = tally.ToResult();
        daily.TrySetResult(result);

        return result;
    }

    private async Task ServeWaitingEquipmentAsync(CancellationToken cancellationToken)
    {
        while (_queue.TryTakeEquipment(out TakenEquipment? taken))
            await ServeEquipmentAsync(taken, cancellationToken);
    }

    private async Task<ReportLoadResult> ServeEquipmentAsync(TakenEquipment taken, CancellationToken cancellationToken)
    {
        Tally tally = new();
        List<StatusChange> changes = [];
        IReadOnlyList<EquipmentStatus> statuses = [];

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!taken.OnlyIfMissing || (await StatusesOfAsync(taken.Equipment, cancellationToken)).Count == 0)
                await RefreshOneAsync(taken.Equipment, changes, tally, cancellationToken);

            statuses = await StatusesOfAsync(taken.Equipment, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            tally.Problems.Add(Interrupted);
            throw;
        }
        catch (Exception failure)
        {
            tally.Problems.Add(failure.Message);
        }
        finally
        {
            Notify(taken.Equipment, statuses, changes, tally);
        }

        return tally.ToResult();
    }

    private Task<IReadOnlyList<EquipmentStatus>> StatusesOfAsync(
        QueuedEquipment equipment,
        CancellationToken cancellationToken)
    {
        return _store.GetStatusesAsync(equipment.Scope.Cnpjs, [equipment.EquipmentKey], cancellationToken);
    }

    private void Notify(
        QueuedEquipment equipment,
        IReadOnlyList<EquipmentStatus> statuses,
        List<StatusChange> changes,
        Tally tally)
    {
        EquipmentStatus? status = MostRecent(statuses);
        EquipmentStatus? previous = MostRecent(statuses
            .Select(found => changes.FindLast(change => change.Current.Cnpj == found.Cnpj) is StatusChange change
                ? change.Previous
                : found)
            .OfType<EquipmentStatus>());
        bool failed = status is null || tally.Problems.Count > 0;

        EquipmentCompletion completion = _queue.Complete(
            equipment, new EquipmentOutcome(tally.ReportsRead, failed));

        _notifier.EquipmentRefreshed(new EquipmentRefreshedNotice(
            equipment.EquipmentKey,
            status,
            previous?.Overall,
            failed,
            completion.Interested,
            statuses.Select(found => found.Cnpj).ToHashSet(StringComparer.Ordinal)));

        foreach (UserProgress advanced in completion.Advanced)
            _notifier.Advanced(advanced.UserKey, advanced.Progress);

        foreach (FinishedRefresh finished in completion.Finished)
        {
            _notifier.Finished(
                finished.UserKey,
                new LoadFinishedNotice(
                    finished.Failed ? LoadFinishedNotice.Failed : LoadFinishedNotice.Succeeded,
                    _time.GetUtcNow().UtcDateTime,
                    finished.Done,
                    finished.Total,
                    finished.ReportsRead));
        }
    }

    private static EquipmentStatus? MostRecent(IEnumerable<EquipmentStatus> statuses)
    {
        return statuses
            .OrderByDescending(found => found.LastReportDate)
            .FirstOrDefault();
    }

    private async Task RefreshOneAsync(
        QueuedEquipment asked,
        List<StatusChange> changes,
        Tally tally,
        CancellationToken cancellationToken)
    {
        foreach (string cnpj in asked.Scope.Cnpjs)
        {
            CompanyScope company = CompanyScope.OfCnpjs([cnpj]);

            Page<SampleAnalysis> analyses = await _labTests.GetAnalysesOfEquipmentAsync(
                company, asked.EquipmentKey, MostRecentAnalyses, cancellationToken);

            if (analyses.Items.Count == 0) continue;

            TestedEquipment equipment = TestedEquipment.Gather(analyses.Items)[0];

            EquipmentNameplate? nameplate = equipment.SerialNumber is null
                ? null
                : await _nameplates.GetNameplateOfAsync(equipment.SerialNumber, cancellationToken);

            IReadOnlyList<ProtocolReport> reports = await _labTests.GetReportsOfProtocolsAsync(
                company,
                [.. equipment.Reports.Select(report => report.ProtocoloLactec)],
                cancellationToken);

            ProjectedEquipment projected = ProjectedEquipment.From(
                equipment, nameplate, analyses.TotalCount, reports);

            ProjectionReading reading = await _projection.ReadAsync(
                company,
                projected,
                [.. projected.Identifications.Take(LabResultsConsultation.MaxReportsRead)],
                _options.PauseBetweenPdfs,
                cancellationToken);

            tally.ReportsRead += reading.ReportsRead;
            tally.ReportsUnreadable += reading.ReportsUnreadable;

            if (reading.Change is StatusChange change)
            {
                changes.Add(change);
                tally.EquipmentUpdated++;
            }
            else
            {
                tally.Problems.Add(NotProjected);
            }
        }
    }

    private async Task LoadActiveCompaniesAsync(Tally tally, CancellationToken cancellationToken)
    {
        IReadOnlyList<LoadScope> scopes;

        try
        {
            scopes = await _store.GetActiveScopesAsync(cancellationToken);
        }
        catch (ReportProjectionUnavailableException failure)
        {
            tally.Problems.Add(failure.Message);
            return;
        }

        Budget budget = new(_options.MaxPdfsPerRun);

        foreach (LoadScope scope in scopes)
        {
            cancellationToken.ThrowIfCancellationRequested();

            await ServeWaitingEquipmentAsync(cancellationToken);

            try
            {
                await LoadCompanyAsync(scope, budget, tally, cancellationToken);
            }
            catch (Exception failure) when (IsSourceFailure(failure))
            {
                tally.Problems.Add(failure.Message);
            }
        }
    }

    private async Task LoadCompanyAsync(
        LoadScope scope,
        Budget budget,
        Tally tally,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<CompanyProtocol> protocols = await _source
            .GetProtocolsOfCompanyAsync(scope.Cnpj, cancellationToken);

        IReadOnlyList<TestedEquipment> equipmentList = TestedEquipment.Gather(protocols.Select(AnalysisOf));

        ILookup<string, ProtocolReport> reportsOfProtocol = protocols
            .SelectMany(protocol => protocol.Reports)
            .ToLookup(report => report.ProtocoloLactec, StringComparer.Ordinal);

        Dictionary<string, List<ProtocolReport>> reportsOfEquipment = equipmentList.ToDictionary(
            equipment => equipment.EquipmentKey,
            equipment => equipment.Reports
                .SelectMany(report => reportsOfProtocol[report.ProtocoloLactec])
                .ToList(),
            StringComparer.Ordinal);

        Dictionary<string, string> equipmentOfReport = new(StringComparer.OrdinalIgnoreCase);

        foreach (TestedEquipment equipment in equipmentList)
        {
            foreach (ProtocolReport report in reportsOfEquipment[equipment.EquipmentKey])
                equipmentOfReport.TryAdd(report.Identification, equipment.EquipmentKey);
        }

        DateOnly today = DateOnly.FromDateTime(_time.GetUtcNow().UtcDateTime);

        bool caughtUp = await ReadNewReportsAsync(scope, equipmentOfReport, today, budget, tally, cancellationToken);

        await RetryUnreadableAsync(scope.Cnpj, today, budget, tally, cancellationToken);

        await ProjectStatusesAsync(
            scope.Cnpj, equipmentList, reportsOfEquipment, caughtUp, tally, cancellationToken);

        await _store.SaveRunAsync(scope.Cnpj, _time.GetUtcNow().UtcDateTime, cancellationToken);
    }

    private async Task<bool> ReadNewReportsAsync(
        LoadScope scope,
        Dictionary<string, string> equipmentOfReport,
        DateOnly today,
        Budget budget,
        Tally tally,
        CancellationToken cancellationToken)
    {
        DateTime? from = scope.ProcessedUntilIssueDate?.AddDays(-ReportLoadOptions.SlackDays);
        DateTime processedUntil = scope.ProcessedUntilIssueDate ?? DateTime.MinValue;
        SignedReportCursor? cursor = null;
        int sourceFailures = 0;

        while (true)
        {
            IReadOnlyList<SignedReportPointer> batch = await _source.NextSignedReportsAsync(
                scope.Cnpj, from, cursor, _options.BatchSize, cancellationToken);

            if (batch.Count == 0) return true;

            Dictionary<Guid, ReadingControl> controls = (await _store.GetControlsAsync(
                    [.. batch.Select(pointer => pointer.SignedFileId).Distinct()], cancellationToken))
                .ToDictionary(control => control.SignedFileId);

            SignedReportPointer? last = null;
            bool stopped = false;

            foreach (SignedReportPointer pointer in batch)
            {
                cancellationToken.ThrowIfCancellationRequested();

                ReadingControl? control = controls.GetValueOrDefault(pointer.SignedFileId);

                if (ReadingPolicy.ShouldRead(control, today))
                {
                    if (sourceFailures >= _options.MaxConsecutiveSourceFailures)
                        tally.Problems.Add("A fonte dos laudos assinados deixou de entregar os arquivos durante a carga.");

                    if (budget.IsSpent || sourceFailures >= _options.MaxConsecutiveSourceFailures)
                    {
                        stopped = true;
                        break;
                    }

                    bool sourceFailed = await ReadOneAsync(
                        scope.Cnpj,
                        pointer,
                        equipmentOfReport.GetValueOrDefault(pointer.Identification),
                        control,
                        budget,
                        tally,
                        cancellationToken);

                    sourceFailures = sourceFailed ? sourceFailures + 1 : 0;

                    await ServeWaitingEquipmentAsync(cancellationToken);
                }

                last = pointer;
            }

            if (last is not null)
            {
                if (last.IssueDate > processedUntil) processedUntil = last.IssueDate;

                await _store.SaveProgressAsync(scope.Cnpj, processedUntil, last.ReportId, cancellationToken);

                cursor = new SignedReportCursor(last.IssueDate, last.ReportId);
            }

            if (stopped) return false;

            if (batch.Count < _options.BatchSize) return true;
        }
    }

    private async Task RetryUnreadableAsync(
        string cnpj,
        DateOnly today,
        Budget budget,
        Tally tally,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<StoredReading> unreadable = await _store.GetUnreadableReadingsAsync(cnpj, cancellationToken);
        int sourceFailures = 0;

        foreach (StoredReading stored in unreadable.Where(stored => ReadingPolicy.ShouldRead(stored.Control, today)))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (budget.IsSpent || sourceFailures >= _options.MaxConsecutiveSourceFailures) return;

            bool sourceFailed = await ReadOneAsync(
                cnpj,
                new SignedReportPointer(
                    stored.ReportId,
                    stored.Identification,
                    stored.IssueDate ?? default,
                    stored.SignedFileId),
                stored.EquipmentKey,
                stored.Control,
                budget,
                tally,
                cancellationToken);

            sourceFailures = sourceFailed ? sourceFailures + 1 : 0;

            await ServeWaitingEquipmentAsync(cancellationToken);
        }
    }

    private async Task<bool> ReadOneAsync(
        string cnpj,
        SignedReportPointer pointer,
        string? equipmentKey,
        ReadingControl? control,
        Budget budget,
        Tally tally,
        CancellationToken cancellationToken)
    {
        SignedReportFindings findings;
        bool sourceFailed = false;

        try
        {
            findings = await _source.ReadAsync(pointer.SignedFileId, cancellationToken);
        }
        catch (ReportDocumentSourceUnavailableException)
        {
            findings = SignedReportFindings.Unreadable;
            sourceFailed = true;
        }

        await _store.SaveReadingAsync(
            new StoredReading(
                pointer.SignedFileId,
                pointer.ReportId,
                pointer.Identification,
                cnpj,
                equipmentKey,
                pointer.IssueDate == default ? null : pointer.IssueDate,
                findings.Outcome,
                SignedReportFindings.ExtractorVersion,
                _time.GetUtcNow().UtcDateTime,
                ReadingPolicy.NextAttempt(control),
                findings.Chromatography,
                findings.PhysicalChemical),
            cancellationToken);

        budget.Spend();
        tally.ReportsRead++;

        if (!findings.Readable) tally.ReportsUnreadable++;

        await Task.Delay(_options.PauseBetweenPdfs, _time, cancellationToken);

        return sourceFailed;
    }

    private async Task ProjectStatusesAsync(
        string cnpj,
        IReadOnlyList<TestedEquipment> equipmentList,
        Dictionary<string, List<ProtocolReport>> reportsOfEquipment,
        bool caughtUp,
        Tally tally,
        CancellationToken cancellationToken)
    {
        if (equipmentList.Count == 0) return;

        ILookup<string, ReadSummary> summaries = (await _store.GetReadSummariesAsync(cnpj, null, cancellationToken))
            .ToLookup(summary => summary.Identification, StringComparer.OrdinalIgnoreCase);

        string[] serialNumbers = [.. equipmentList
            .Select(equipment => equipment.SerialNumber)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)];

        Dictionary<string, EquipmentNameplate> nameplates = serialNumbers.Length == 0
            ? []
            : (await _nameplates.GetNameplatesOfAsync(serialNumbers, cancellationToken))
                .GroupBy(nameplate => nameplate.SerialNumber, StringComparer.Ordinal)
                .ToDictionary(found => found.Key, found => found.First(), StringComparer.Ordinal);

        DateTime now = _time.GetUtcNow().UtcDateTime;
        List<EquipmentStatus> statuses = [];

        foreach (TestedEquipment equipment in equipmentList)
        {
            ProjectedEquipment projected = ProjectedEquipment.From(
                equipment,
                equipment.SerialNumber is null ? null : nameplates.GetValueOrDefault(equipment.SerialNumber),
                equipment.Reports.Count,
                reportsOfEquipment[equipment.EquipmentKey]);

            List<ReadSummary> ofEquipment = [.. projected.Identifications
                .SelectMany(identification => summaries[identification])];

            if (caughtUp || ofEquipment.Count > 0)
                statuses.Add(EquipmentStatusRule.Of(cnpj, projected, ofEquipment, now));
        }

        await _store.SaveStatusesAsync(cnpj, statuses, cancellationToken);

        tally.EquipmentUpdated += statuses.Count;
    }

    private static SampleAnalysis AnalysisOf(CompanyProtocol protocol)
    {
        return new SampleAnalysis(
            protocol.ProtocoloLactec,
            protocol.Identification,
            protocol.SerialNumber,
            protocol.Company,
            protocol.IssueDate,
            protocol.AnalysisEndDate,
            []);
    }

    private static bool IsSourceFailure(Exception failure)
    {
        return failure is ReportDocumentSourceUnavailableException
            or LabTestSourceUnavailableException
            or NameplateSourceUnavailableException
            or ReportProjectionUnavailableException;
    }

    private sealed class Budget(int pdfs)
    {
        private int _left = pdfs;

        public bool IsSpent => _left <= 0;

        public void Spend() => _left--;
    }

    private sealed class Tally
    {
        public int ReportsRead { get; set; }

        public int ReportsUnreadable { get; set; }

        public int EquipmentUpdated { get; set; }

        public List<string> Problems { get; } = [];

        public ReportLoadResult ToResult()
        {
            return new ReportLoadResult(ReportsRead, ReportsUnreadable, EquipmentUpdated, [.. Problems]);
        }
    }
}
