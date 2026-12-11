using System.Text.RegularExpressions;

using Portal.Application.LabResults.Ports.Inbound;
using Portal.Application.LabResults.Ports.Outbound;
using Portal.Application.Paging;
using Portal.Application.ReportDocuments;
using Portal.Application.ReportDocuments.Exceptions;
using Portal.Application.ReportProjection;
using Portal.Application.Reports;
using Portal.Domain.LabResults;
using Portal.Domain.Reports;

namespace Portal.Application.LabResults.UseCases;

public sealed partial class ClientLabResultsConsultation(
    IClientLabResultsRepository results,
    IReportDocumentRepository reports) : IForConsultingClientLabResults
{
    private const string SaoPauloTimeZone = "America/Sao_Paulo";
    private static readonly TimeZoneInfo PortalTimeZone = TimeZoneInfo.FindSystemTimeZoneById(SaoPauloTimeZone);
    private static readonly PageRequest MostRecentAnalysesOfEquipment = new(1, LabResultsConsultation.MaxAnalysesPerEquipment);
    private static readonly PageRequest WholeArchive = new(1, EquipmentReportArchive.MaxReports);

    public Task<Page<ClientEquipment>> ListEquipmentAsync(
        EquipmentSearch? search, OverallStatus? status, PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        return results.ListEquipmentAsync(search, status, page, cancellationToken);
    }

    public Task<IReadOnlyDictionary<OverallStatus, int>> CountEquipmentByStatusAsync(
        EquipmentSearch? search, CancellationToken cancellationToken) =>
        results.CountEquipmentByStatusAsync(search, cancellationToken);

    public Task<ClientEquipment?> GetEquipmentAsync(string equipmentId, CancellationToken cancellationToken) =>
        results.GetEquipmentAsync(RequiredId(equipmentId), cancellationToken);

    public Task<Page<ClientAnalysis>?> ListAnalysesOfEquipmentAsync(
        string equipmentId,
        PageRequest page,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        return results.ListAnalysesOfEquipmentAsync(RequiredId(equipmentId), page, cancellationToken);
    }

    public Task<ClientReportDetail?> GetReportDetailAsync(string reportId, CancellationToken cancellationToken) =>
        results.GetReportDetailAsync(RequiredId(reportId), cancellationToken);

    public async Task<Stream?> GetReportFileAsync(
        string equipmentId,
        string reportId,
        CancellationToken cancellationToken)
    {
        string requestedEquipmentId = RequiredId(equipmentId);
        string requestedReportId = RequiredId(reportId);
        ClientReportDetail? detail = await results.GetReportDetailAsync(requestedReportId, cancellationToken);

        if (detail is null) return null;

        if (detail.Analysis.Equipment?.Id is not string associatedEquipmentId
            || !string.Equals(associatedEquipmentId, requestedEquipmentId, StringComparison.Ordinal))
            return null;

        PublishedReportFile? file = await reports.GetFileAsync(requestedReportId, cancellationToken);
        return file is null ? null : new MemoryStream(file.Content, writable: false);
    }

    public async Task<EquipmentReportArchive?> OpenReportArchiveAsync(
        string equipmentId,
        CancellationToken cancellationToken)
    {
        string requestedEquipmentId = RequiredId(equipmentId);
        Page<ClientAnalysis>? analyses = await results.ListAnalysesOfEquipmentAsync(
            requestedEquipmentId, WholeArchive, cancellationToken);

        if (analyses is null) return null;

        if (analyses.TotalCount > EquipmentReportArchive.MaxReports)
            throw new ReportArchiveTooLargeException(analyses.TotalCount, EquipmentReportArchive.MaxReports);

        return new EquipmentReportArchive(
            requestedEquipmentId,
            analyses.Items
                .Where(analysis => analysis.PdfAvailable)
                .OrderByDescending(analysis => analysis.PublishedAt)
                .Select(analysis => new ReportArchiveCandidate(
                    analysis.ReportId,
                    ArchiveTypeOf(analysis.AnalysisType),
                    DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(analysis.PublishedAt, PortalTimeZone).DateTime),
                    analysis.ReportCode)),
            (reportId, token) => GetReportFileAsync(requestedEquipmentId, reportId, token));
    }

    private static ReportAnalysisType ArchiveTypeOf(string? analysisType) => analysisType switch
    {
        "physical-chemical" => ReportAnalysisType.PhysicalChemical,
        "chromatography" => ReportAnalysisType.Chromatography,
        _ => ReportAnalysisType.Other
    };

    public async Task<SampleHealthIndicators?> GetHealthIndicatorsAsync(
        string equipmentId,
        string? selectedAnalysisId,
        CancellationToken cancellationToken)
    {
        string requestedEquipmentId = RequiredId(equipmentId);
        ClientEquipment? equipment = await results.GetEquipmentAsync(requestedEquipmentId, cancellationToken);
        if (equipment is null) return null;

        Page<ClientAnalysis>? page = await results.ListAnalysesOfEquipmentAsync(
            requestedEquipmentId, MostRecentAnalysesOfEquipment, cancellationToken);
        if (page is null) return null;

        IReadOnlyList<ClientAnalysis> analyses = page.Items;
        ClientAnalysis? selected = await FindSelectedAnalysisAsync(
            requestedEquipmentId, selectedAnalysisId, analyses, cancellationToken);
        if (!string.IsNullOrWhiteSpace(selectedAnalysisId) && selected is null) return null;

        if (analyses.Count == 0)
        {
            return new SampleHealthIndicators(
                equipment.SerialNumber,
                equipment.Tag ?? equipment.SerialNumber ?? string.Empty,
                AnalysisSeries.Build(requestedEquipmentId, []),
                AnalysisSeries.Build(requestedEquipmentId, []),
                null,
                [],
                [])
            {
                Tag = equipment.Tag,
                NominalVoltage = VoltageText(equipment.PrimaryVoltageKv),
                Oil = InsulatingOil.Recognize(equipment.OilType)
            };
        }

        List<ClientAnalysis> reportSources = [.. analyses];
        if (selected is not null && !reportSources.Any(analysis =>
            string.Equals(analysis.ReportId, selected.ReportId, StringComparison.Ordinal)))
            reportSources.Add(selected);

        List<SampleAnalysis> mapped = reportSources.Select(analysis => ToSampleAnalysis(requestedEquipmentId, analysis)).ToList();
        SampleAnalysis? selectedMapped = selected is null ? null : ToSampleAnalysis(requestedEquipmentId, selected);
        string identification = selectedMapped?.Identification ?? mapped[0].Identification;

        ClientAnalysis? physicalChemicalReport = FindReportSource(
            reportSources, mapped, selectedMapped, ReportAnalysisType.PhysicalChemical);
        ClientAnalysis? gasReport = FindReportSource(
            reportSources, mapped, selectedMapped, ReportAnalysisType.Chromatography);
        ReportConclusion? physicalChemicalCurrent = CurrentConclusionOf(physicalChemicalReport);
        ReportConclusion? gasCurrent = CurrentConclusionOf(gasReport);

        return new SampleHealthIndicators(
            equipment.SerialNumber,
            identification,
            AnalysisSeries.Build(requestedEquipmentId, mapped.Where(analysis => analysis.HasPhysicalChemicalProperty)),
            AnalysisSeries.Build(requestedEquipmentId, mapped.Where(analysis => analysis.HasDissolvedGas)),
            selectedMapped,
            GatherUnmappedResults(mapped),
            [.. mapped.SelectMany(analysis => analysis.CheckTotalizers())])
        {
            Tag = equipment.Tag,
            NominalVoltage = VoltageText(equipment.PrimaryVoltageKv),
            Oil = InsulatingOil.Recognize(equipment.OilType),
            // Cada bloco lista os laudos de todas as analises do tipo, do mais recente para o
            // mais antigo, como no modo que le os laudos em PDF.
            PhysicalChemicalReports = ConclusionsOf(reportSources, mapped, ReportAnalysisType.PhysicalChemical),
            GasReports = ConclusionsOf(reportSources, mapped, ReportAnalysisType.Chromatography),
            // O medidor usa o laudo da analise escolhida, ou o mais recente do tipo; a
            // classificacao tecnica dele e a conformidade, como o laudo lido do PDF.
            PhysicalChemicalResult = physicalChemicalCurrent?.ResultLabel,
            PhysicalChemicalConformity = physicalChemicalCurrent?.Conformity,
            GasResult = gasCurrent?.ResultLabel,
            GasConformity = gasCurrent?.Conformity
        };
    }

    private async Task<ClientAnalysis?> FindSelectedAnalysisAsync(
        string equipmentId,
        string? selectedAnalysisId,
        IReadOnlyList<ClientAnalysis> listed,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(selectedAnalysisId)) return null;

        ClientAnalysis? inPage = listed.FirstOrDefault(analysis =>
            string.Equals(analysis.ReportId, selectedAnalysisId, StringComparison.Ordinal));
        if (inPage is not null) return inPage;

        ClientAnalysis? selected = await results.GetAnalysisAsync(selectedAnalysisId, cancellationToken);
        return selected?.Equipment is not null
            && string.Equals(selected.Equipment.Id, equipmentId, StringComparison.Ordinal)
                ? selected
                : null;
    }

    private static SampleAnalysis ToSampleAnalysis(string equipmentId, ClientAnalysis analysis)
    {
        DateTimeOffset publishedAt = analysis.PublishedAt;
        DateTime localPublicationDate = TimeZoneInfo.ConvertTime(publishedAt, PortalTimeZone).DateTime;

        return new SampleAnalysis(
            analysis.Id,
            analysis.ReportId,
            analysis.TestId,
            analysis.Quote.Protocol,
            equipmentId,
            analysis.ReportCode,
            analysis.Company.Name,
            publishedAt,
            localPublicationDate,
            analysis.Measurements.Select(ClientMeasurementMapper.Map));
    }

    private static ClientAnalysis? FindReportSource(
        IReadOnlyList<ClientAnalysis> sources,
        IReadOnlyList<SampleAnalysis> mapped,
        SampleAnalysis? selected,
        ReportAnalysisType type)
    {
        SampleAnalysis? chosen = selected is not null && HasType(selected, type)
            ? selected
            : mapped.FirstOrDefault(analysis => HasType(analysis, type));

        return chosen is null
            ? null
            : sources.FirstOrDefault(source => string.Equals(
                source.ReportId, chosen.ReportId, StringComparison.Ordinal));
    }

    private static bool HasType(SampleAnalysis analysis, ReportAnalysisType type) => type switch
    {
        ReportAnalysisType.PhysicalChemical => analysis.HasPhysicalChemicalProperty,
        ReportAnalysisType.Chromatography => analysis.HasDissolvedGas,
        _ => false
    };

    /// <summary>
    /// Os laudos de todas as analises do tipo, do mais recente para o mais antigo, com o mesmo
    /// teto de laudos do modo que le os PDFs. As duas listas vem na mesma ordem: a analise de
    /// indice i em <paramref name="sources"/> e a de indice i em <paramref name="mapped"/>.
    /// </summary>
    private static IReadOnlyList<ReportConclusion> ConclusionsOf(
        IReadOnlyList<ClientAnalysis> sources,
        IReadOnlyList<SampleAnalysis> mapped,
        ReportAnalysisType type) =>
        [.. sources
            .Where((_, index) => HasType(mapped[index], type))
            .DistinctBy(source => source.ReportId, StringComparer.Ordinal)
            .OrderByDescending(source => source.PublishedAt)
            .Take(LabResultsConsultation.MaxReportsRead)
            .Select(ConclusionOf)];

    private static ReportConclusion? CurrentConclusionOf(ClientAnalysis? analysis) =>
        analysis is null ? null : ConclusionOf(analysis);

    private static ReportConclusion ConclusionOf(ClientAnalysis analysis)
    {
        Conformity? conformity = ConformityText.Parse(analysis.TechnicalClassification?.Trim().ToLowerInvariant());

        return new ReportConclusion(
            analysis.ReportCode,
            TimeZoneInfo.ConvertTime(analysis.PublishedAt, PortalTimeZone).DateTime,
            ClassificationLabel(conformity, analysis.TechnicalClassification),
            conformity,
            string.IsNullOrWhiteSpace(analysis.TestType) ? null : analysis.TestType.Trim(),
            ParagraphsOf(analysis.Conclusion));
    }

    /// <summary>
    /// O rotulo da classificacao com as mesmas palavras do portal. Texto que nao e uma das
    /// tres classificacoes segue como veio, sem cor: e o que o laboratorio escreveu.
    /// </summary>
    private static string? ClassificationLabel(Conformity? conformity, string? classification) => conformity switch
    {
        Conformity.Normal => "Normal",
        Conformity.Warning => "Alerta",
        Conformity.NonConforming => "Não conforme",
        _ => string.IsNullOrWhiteSpace(classification) ? null : classification.Trim()
    };

    private static IReadOnlyList<string> ParagraphsOf(string? text) => string.IsNullOrWhiteSpace(text)
        ? []
        : [.. BlankLine().Split(text)
            .Select(paragraph => paragraph.Trim())
            .Where(paragraph => paragraph.Length > 0)];

    [GeneratedRegex(@"\r?\n[ \t]*\r?\n")]
    private static partial Regex BlankLine();

    private static IReadOnlyList<UnreadableResult> GatherUnmappedResults(IEnumerable<SampleAnalysis> analyses)
    {
        return [.. analyses
            .SelectMany(analysis => analysis.Measurements.Select(measurement => new { analysis, measurement }))
            .Where(pair => pair.measurement.MeasuredItem.Role == MeasuredItemKind.Other
                || pair.measurement.Value is MeasuredValue.UninterpretedText)
            .Select(pair => new UnreadableResult(
                pair.measurement.MeasuredItem.SourceCode ?? pair.measurement.MeasuredItem.Code,
                pair.measurement.MeasuredItem.Label,
                ResultText(pair.measurement.Value),
                pair.analysis.ProtocoloLactec,
                pair.analysis.AnalysisId,
                pair.measurement.MeasuredItem.Unit,
                pair.measurement.MeasuredItem.TestMethod,
                pair.measurement.MeasuredItem.RegulatoryLimit,
                ResultKind(pair.measurement.Value)))];
    }

    private static string ResultText(MeasuredValue result) => result switch
    {
        MeasuredValue.Quantity quantity => ClientMeasurementMapper.DecimalText(quantity.NumericValue),
        MeasuredValue.NotDetected => "not-detected",
        MeasuredValue.TestNotPerformed => "not-performed",
        MeasuredValue.UninterpretedText text => text.OriginalText,
        _ => string.Empty
    };

    private static string ResultKind(MeasuredValue result) => result switch
    {
        MeasuredValue.Quantity => "quantity",
        MeasuredValue.NotDetected => "not-detected",
        MeasuredValue.TestNotPerformed => "not-performed",
        MeasuredValue.UninterpretedText => "text",
        _ => "unknown"
    };

    private static string? VoltageText(decimal? voltage) => voltage is null
        ? null
        : $"{ClientMeasurementMapper.DecimalText(voltage.Value)} kV";

    private static string RequiredId(string? value) => string.IsNullOrWhiteSpace(value)
        ? throw new ArgumentException("O identificador não pode ser vazio.", nameof(value))
        : value.Trim();
}
