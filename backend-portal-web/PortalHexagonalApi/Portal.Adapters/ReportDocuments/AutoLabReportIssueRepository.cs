using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

using Portal.Adapters.AutoLab;
using Portal.Application.CompanyRecords;
using Portal.Application.CompanyRecords.Exceptions;
using Portal.Application.Paging;
using Portal.Application.ReportDocuments;
using Portal.Application.ReportDocuments.Exceptions;
using Portal.Application.ReportDocuments.Ports.Outbound;
using Portal.Application.Visibility;
using Portal.Domain.Reports;

namespace Portal.Adapters.ReportDocuments;

/// <summary>
/// Relatorios e arquivos assinados do AutoLAB. Toda operacao parte das emissoes que
/// <see cref="ICompanyRecordsSource"/> entregou para o escopo: a identificacao e o
/// identificador que chegam de fora so escolhem entre elas, e um arquivo so e lido pelo
/// ponteiro de uma emissao autorizada.
///
/// <c>vwRelatoriosEnsaios</c> entra apenas para as colunas baratas, uma emissao por vez pelo
/// <c>Oid</c>; ela nunca e filtrada por lista. Emissao que a view nao mostra nao e servida.
/// </summary>
public sealed class AutoLabReportIssueRepository : IReportIssueRepository
{
    private const string FindingsCacheKey = "signed-report-findings";

    private const string LaboratoryCacheKey = "report-laboratory";

    private const string UnrecognizedSituationCacheKey = "unrecognized-report-situation";

    private static readonly MemoryCacheEntryOptions FindingsLifetime = new()
    {
        SlidingExpiration = TimeSpan.FromHours(12)
    };

    private readonly AutoLabDbContext _database;
    private readonly ICompanyRecordsSource _companyRecords;
    private readonly AutoLabQueryLimits _limits;
    private readonly IMemoryCache _findings;
    private readonly ILogger<AutoLabReportIssueRepository> _logger;

    public AutoLabReportIssueRepository(
        AutoLabDbContext database,
        ICompanyRecordsSource companyRecords,
        AutoLabQueryLimits limits,
        IMemoryCache findings,
        ILogger<AutoLabReportIssueRepository> logger)
    {
        _database = database;
        _companyRecords = companyRecords;
        _limits = limits;
        _findings = findings;
        _logger = logger;
    }

    public async Task<SignedReportDocument?> GetSignedDocumentOfAsync(
        CompanyScope scope,
        string reportIdentification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);

        if (string.IsNullOrWhiteSpace(reportIdentification)) return null;

        List<CompanyReportRow> signed = [.. IssuesOf(
                await AuthorizedReportsAsync(scope, cancellationToken), reportIdentification.Trim())
            .Where(report => report.SignedFileId is not null)];

        if (signed.Count == 0) return null;

        HashSet<Guid> live = await LiveFilesAmongAsync(signed, cancellationToken);

        CompanyReportRow? current = InOrderOfIssue(signed)
            .FirstOrDefault(report => live.Contains(report.SignedFileId!.Value));

        return current is null
            ? null
            : await DocumentOfAsync(current.SignedFileId!.Value, cancellationToken);
    }

    public async Task<IReadOnlySet<string>> GetIdentificationsWithSignedDocumentAsync(
        CompanyScope scope,
        IReadOnlyCollection<string> reportIdentifications,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(reportIdentifications);

        string[] wanted = [.. reportIdentifications
            .Where(identification => !string.IsNullOrWhiteSpace(identification))
            .Select(identification => identification.Trim())
            .Distinct(StringComparer.Ordinal)];

        if (wanted.Length == 0) return new HashSet<string>(StringComparer.Ordinal);

        HashSet<string> asked = new(wanted, StringComparer.OrdinalIgnoreCase);

        List<CompanyReportRow> candidates = [.. (await AuthorizedReportsAsync(scope, cancellationToken))
            .Where(report => report.SignedFileId is not null
                && report.Identification is not null
                && asked.Contains(report.Identification.Trim()))];

        if (candidates.Count == 0) return new HashSet<string>(StringComparer.Ordinal);

        HashSet<Guid> live = await LiveFilesAmongAsync(candidates, cancellationToken);

        HashSet<string> signed = new(
            candidates
                .Where(report => live.Contains(report.SignedFileId!.Value))
                .Select(report => report.Identification!.Trim()),
            StringComparer.OrdinalIgnoreCase);

        return new HashSet<string>(wanted.Where(signed.Contains), StringComparer.Ordinal);
    }

    public async Task<IReadOnlyList<ReportReading>> ReadReportsAsync(
        CompanyScope scope,
        IReadOnlyList<string> reportIdentifications,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(reportIdentifications);

        string[] wanted = [.. reportIdentifications
            .Where(identification => !string.IsNullOrWhiteSpace(identification))
            .Select(identification => identification.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)];

        if (wanted.Length == 0) return [];

        IReadOnlyList<CompanyReportRow> authorized = await AuthorizedReportsAsync(scope, cancellationToken);

        List<List<CompanyReportRow>> issues = [.. wanted
            .Select(identification => InOrderOfIssue(IssuesOf(authorized, identification)).ToList())
            .Where(ofReport => ofReport.Count > 0)];

        List<CompanyReportRow> signed = [.. issues
            .SelectMany(ofReport => ofReport)
            .Where(report => report.SignedFileId is not null)];

        HashSet<Guid> live = signed.Count == 0 ? [] : await LiveFilesAmongAsync(signed, cancellationToken);

        List<ReportReading> readings = [];

        foreach (List<CompanyReportRow> ofReport in issues)
        {
            cancellationToken.ThrowIfCancellationRequested();

            CompanyReportRow? servable = ofReport
                .FirstOrDefault(report => report.SignedFileId is Guid fileId && live.Contains(fileId));

            SignedReportFindings findings = servable is null
                ? SignedReportFindings.None
                : await FindingsOfAsync(servable.SignedFileId!.Value, cancellationToken);

            CompanyReportRow shown = servable ?? ofReport[0];

            readings.Add(new ReportReading(
                shown.Identification!.Trim(),
                shown.IssueDate,
                findings.Chromatography,
                findings.PhysicalChemical)
            {
                Origin = servable is null
                    ? null
                    : new SignedReportOrigin(
                        servable.Cnpj,
                        servable.Id,
                        servable.SignedFileId!.Value,
                        findings.Outcome)
            });
        }

        return readings;
    }

    public async Task<Page<LabReport>> ListReportsAsync(
        CompanyScope scope,
        string? quoteCode,
        string? laboratory,
        PageRequest page,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(page);

        IEnumerable<CompanyReportRow> authorized = await AuthorizedReportsAsync(scope, cancellationToken);

        if (quoteCode is not null)
            authorized = authorized.Where(report => report.QuoteCode is not null
                && string.Equals(report.QuoteCode.Trim(), quoteCode.Trim(), StringComparison.OrdinalIgnoreCase));

        if (laboratory is not null)
            authorized = await OfLaboratoryAsync([.. authorized], laboratory, cancellationToken);

        Page<CompanyReportRow> reports = Page<CompanyReportRow>.Of(
            authorized
                .OrderByDescending(report => report.PublicationDate)
                .ThenByDescending(report => report.IssueDate)
                .ThenBy(report => report.Id),
            page);

        List<LabReport> listed = [];

        foreach (CompanyReportRow report in reports.Items)
        {
            ReportViewRow? shown = await ViewRowOfAsync(report.Id, cancellationToken);

            if (shown is null) continue;

            RememberLaboratory(report.Id, shown.Nome);

            listed.Add(new LabReport(
                report.Id,
                Stated(report.Identification),
                Stated(report.RequestNumber),
                Stated(report.QuoteCode),
                Stated(shown.IDAmostra),
                Stated(shown.Nome),
                Stated(shown.ClienteSolicitante),
                SituationOf(report.Id, shown.SituacaoRelatorio),
                shown.DataFinalProgramadaCliente,
                report.IssueDate,
                report.PublicationDate,
                report.SignedFileId is not null));
        }

        return reports.WithItems<LabReport>(listed);
    }

    public async Task<IReadOnlyList<string>> ListLaboratoriesAsync(
        CompanyScope scope,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);

        Dictionary<Guid, string?> laboratories = await LaboratoriesOfAsync(
            await AuthorizedReportsAsync(scope, cancellationToken),
            cancellationToken);

        return LaboratoryName.Distinct(laboratories.Values);
    }

    public async Task<SignedReportDocument?> GetSignedDocumentOfReportAsync(
        CompanyScope scope,
        Guid reportId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);

        CompanyReportRow? report = (await AuthorizedReportsAsync(scope, cancellationToken))
            .FirstOrDefault(candidate => candidate.Id == reportId);

        if (report?.SignedFileId is not Guid fileId) return null;

        if (await ViewRowOfAsync(report.Id, cancellationToken) is null) return null;

        return await DocumentOfAsync(fileId, cancellationToken);
    }

    private static IEnumerable<CompanyReportRow> IssuesOf(
        IEnumerable<CompanyReportRow> authorized,
        string identification)
    {
        return authorized.Where(report => report.Identification is not null
            && string.Equals(report.Identification.Trim(), identification, StringComparison.OrdinalIgnoreCase));
    }

    private static IOrderedEnumerable<CompanyReportRow> InOrderOfIssue(IEnumerable<CompanyReportRow> issues)
    {
        return issues
            .OrderBy(report => report.IsReplaced)
            .ThenByDescending(report => report.Revision)
            .ThenByDescending(report => report.PublicationDate)
            .ThenByDescending(report => report.IssueDate)
            .ThenBy(report => report.Id);
    }

    private async Task<IReadOnlyList<CompanyReportRow>> AuthorizedReportsAsync(
        CompanyScope scope,
        CancellationToken cancellationToken)
    {
        try
        {
            return await _companyRecords.GetReportsAsync(scope, cancellationToken);
        }
        catch (CompanyRecordsSourceUnavailableException exception)
        {
            throw Unavailable(exception.Message, exception);
        }
    }

    private async Task<HashSet<Guid>> LiveFilesAmongAsync(
        IEnumerable<CompanyReportRow> signed,
        CancellationToken cancellationToken)
    {
        Guid[] fileIds = [.. signed.Select(report => report.SignedFileId!.Value).Distinct()];

        return [.. await AutoLabFetch.BoundedListInChunksAsync(
            fileIds,
            _limits,
            (chunk, rowLimit) => AutoLabQueries.LiveFilesAmong(_database, chunk, rowLimit),
            Unavailable,
            cancellationToken)];
    }

    private async Task<List<CompanyReportRow>> OfLaboratoryAsync(
        IReadOnlyCollection<CompanyReportRow> reports,
        string laboratory,
        CancellationToken cancellationToken)
    {
        Dictionary<Guid, string?> laboratories = await LaboratoriesOfAsync(reports, cancellationToken);

        return [.. reports.Where(report => LaboratoryName.Matches(laboratories[report.Id], laboratory))];
    }

    private async Task<Dictionary<Guid, string?>> LaboratoriesOfAsync(
        IEnumerable<CompanyReportRow> reports,
        CancellationToken cancellationToken)
    {
        Dictionary<Guid, string?> laboratories = [];
        List<Guid> unknown = [];

        foreach (Guid reportId in reports.Select(report => report.Id).Distinct())
        {
            if (_findings.TryGetValue((LaboratoryCacheKey, reportId), out string? known))
                laboratories[reportId] = LaboratoryName.Stated(known);
            else
            {
                laboratories[reportId] = null;
                unknown.Add(reportId);
            }
        }

        if (unknown.Count == 0) return laboratories;

        List<ReportLaboratoryRow> rows = await AutoLabFetch.BoundedListInChunksAsync(
            unknown,
            _limits,
            (chunk, rowLimit) => AutoLabQueries.LaboratoriesOfReports(_database, chunk, rowLimit),
            Unavailable,
            cancellationToken);

        foreach (ReportLaboratoryRow row in rows.DistinctBy(row => row.ReportId))
        {
            RememberLaboratory(row.ReportId, row.Laboratory);
            laboratories[row.ReportId] = LaboratoryName.Stated(row.Laboratory);
        }

        return laboratories;
    }

    private void RememberLaboratory(Guid reportId, string? laboratory)
    {
        _findings.Set((LaboratoryCacheKey, reportId), laboratory ?? string.Empty, FindingsLifetime);
    }

    private async Task<ReportViewRow?> ViewRowOfAsync(Guid reportId, CancellationToken cancellationToken)
    {
        List<ReportViewRow> found = await AutoLabFetch.ListAsync(
            AutoLabQueries.ReportViewRowOf(_database, reportId),
            Unavailable,
            cancellationToken);

        return found.FirstOrDefault();
    }

    private async Task<SignedReportDocument?> DocumentOfAsync(Guid fileId, CancellationToken cancellationToken)
    {
        List<SignedDocumentRow> found = await AutoLabFetch.ListAsync(
            AutoLabQueries.LiveFileOf(_database, fileId),
            Unavailable,
            cancellationToken);

        SignedDocumentRow? document = found.FirstOrDefault();

        if (document?.Content is not { Length: > 0 } stored) return null;

        try
        {
            return new SignedReportDocument(document.FileName, FileDataContent.Decode(stored));
        }
        catch (InvalidDataException exception)
        {
            throw Unavailable("O arquivo assinado do AutoLAB não pôde ser lido.", exception);
        }
    }

    private async Task<SignedReportFindings> FindingsOfAsync(Guid fileId, CancellationToken cancellationToken)
    {
        (string, Guid) key = (FindingsCacheKey, fileId);

        if (_findings.TryGetValue(key, out SignedReportFindings? known) && known is not null) return known;

        SignedReportDocument? document;

        try
        {
            document = await DocumentOfAsync(fileId, cancellationToken);
        }
        catch (ReportDocumentSourceUnavailableException)
        {
            return SignedReportFindings.Unreadable;
        }

        SignedReportFindings findings = document is null
            ? SignedReportFindings.Unreadable
            : SignedReportText.Read(document.Content);

        _findings.Set(key, findings, FindingsLifetime);

        return findings;
    }

    private ReportSituation? SituationOf(Guid reportId, string? situacaoRelatorio)
    {
        ReportSituation? situation = AutoLabReportSituation.Of(situacaoRelatorio);

        if (situation != ReportSituation.Unrecognized) return situation;

        (string, string) warned = (UnrecognizedSituationCacheKey, situacaoRelatorio!.Trim().ToUpperInvariant());

        if (_findings.TryGetValue(warned, out _)) return situation;

        _findings.Set(warned, true, FindingsLifetime);

        _logger.LogWarning(
            "A situacao de laudo {SituacaoRelatorio} do relatorio {ReportId} nao tem traducao no portal e sera exibida como nao reconhecida.",
            situacaoRelatorio,
            reportId);

        return situation;
    }

    private static string? Stated(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static ReportDocumentSourceUnavailableException Unavailable(string message, Exception cause)
    {
        return new ReportDocumentSourceUnavailableException(message, cause);
    }
}
