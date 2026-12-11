using Portal.Application.LabResults;
using Portal.Application.LabResults.Ports.Outbound;
using Portal.Application.LabResults.UseCases;
using Portal.Application.Paging;
using Portal.Application.ReportDocuments;
using Portal.Application.ReportProjection;
using Portal.Application.Reports;
using Portal.Domain.LabResults;
using Portal.Domain.Reports;

using Xunit;

namespace Portal.Tests.BackendLab;

public sealed class ClientLabResultsConsultationTests
{
    [Fact]
    public async Task SeriesUsaIdPersistidoEDataCivilDeSaoPauloMesmoComProtocoloRepetido()
    {
        ClientAnalysis older = Analysis(
            "report-a", "test-a", "eq-87", "PROTOCOLO-REPETIDO",
            DateTimeOffset.Parse("2026-11-14T01:00:00Z"), [Gas("h2", "h2", 1.250m)]);
        ClientAnalysis newer = Analysis(
            "report-b", "test-b", "eq-87", "PROTOCOLO-REPETIDO",
            DateTimeOffset.Parse("2026-11-15T01:00:00Z"), [Gas("h2", "h2", 2.500m)]);
        ClientLabResultsConsultation consultation = Consultation([newer, older]);

        SampleHealthIndicators? indicators = await consultation.GetHealthIndicatorsAsync(
            "eq-87", null, CancellationToken.None);
        Assert.NotNull(indicators);
        SeriesReading[] readings = indicators!.GasSeries.Readings.ToArray();

        Assert.Equal(["report-a", "report-b"], readings.Select(reading => reading.AnalysisId));
        Assert.Equal(new DateTime(2026, 11, 13, 22, 0, 0), readings[0].ReportDate);
        Assert.Equal(new DateTime(2026, 11, 14, 22, 0, 0), readings[1].ReportDate);
        Assert.Equal(1.250m, Assert.IsType<MeasuredValue.Quantity>(readings[0].ValuesByItemCode["h2"]).NumericValue);
        Assert.Equal(2.500m, Assert.IsType<MeasuredValue.Quantity>(readings[1].ValuesByItemCode["h2"]).NumericValue);
    }

    [Fact]
    public async Task MedicaoDesconhecidaPermaneceNaRespostaComUnidadeMetodoLimiteETipo()
    {
        ClientMeasurement unknown = new(
            "new-code", "Medição nova", "uX", "Método M-9", "limite fornecido",
            new ClientMeasurementResult.Quantity(13.120m));
        ClientLabResultsConsultation consultation = Consultation([
            Analysis("report-a", "test-a", "eq-87", "P-1", DateTimeOffset.Parse("2026-11-14T12:00:00Z"), [unknown])]);

        SampleHealthIndicators? indicators = await consultation.GetHealthIndicatorsAsync(
            "eq-87", null, CancellationToken.None);
        Assert.NotNull(indicators);
        UnreadableResult preserved = Assert.Single(indicators!.UnreadableResults);

        Assert.Equal("new-code", preserved.Code);
        Assert.Equal("13.120", preserved.OriginalText);
        Assert.Equal("uX", preserved.Unit);
        Assert.Equal("Método M-9", preserved.Method);
        Assert.Equal("limite fornecido", preserved.ReferenceLimit);
        Assert.Equal("quantity", preserved.ResultKind);
    }

    [Fact]
    public async Task CadastroSemAnalisesDevolveIndicadoresVaziosSemCriarAnaliseFicticia()
    {
        ClientLabResultsConsultation consultation = Consultation([]);

        SampleHealthIndicators? indicators = await consultation.GetHealthIndicatorsAsync(
            "eq-87", null, CancellationToken.None);

        Assert.NotNull(indicators);
        Assert.Null(indicators!.SelectedAnalysis);
        Assert.Empty(indicators.PhysicalChemicalSeries.Readings);
        Assert.Empty(indicators.GasSeries.Readings);
        Assert.Empty(indicators.UnreadableResults);
        Assert.Equal("TAG-87", indicators.Tag);
    }

    [Fact]
    public async Task ClassificacaoTecnicaNaoReconhecidaViraRotuloSemCorEMedidorSemConformidade()
    {
        ClientLabResultsConsultation consultation = Consultation([
            Analysis("report-a", "test-a", "eq-87", "P-1", DateTimeOffset.Parse("2026-11-14T12:00:00Z"), [Gas("h2", "h2", 1m)])]);

        SampleHealthIndicators? indicators = await consultation.GetHealthIndicatorsAsync(
            "eq-87", null, CancellationToken.None);

        ReportConclusion report = Assert.Single(indicators!.GasReports);
        Assert.Equal("report-a", report.Identification);
        Assert.Equal(new DateTime(2026, 11, 14, 9, 0, 0), report.Date);
        Assert.Equal("Classificação técnica", report.ResultLabel);
        Assert.Null(report.Conformity);
        Assert.Equal("Análise cromatográfica", report.Title);
        Assert.Equal(["Conclusão do snapshot"], report.Paragraphs);
        Assert.Empty(indicators.PhysicalChemicalReports);
        Assert.Equal("Classificação técnica", indicators.GasResult);
        Assert.Null(indicators.GasConformity);
        Assert.Null(indicators.PhysicalChemicalConformity);
    }

    [Theory]
    [InlineData("normal", Conformity.Normal, "Normal")]
    [InlineData("alerta", Conformity.Warning, "Alerta")]
    [InlineData(" Nao-Conforme ", Conformity.NonConforming, "Não conforme")]
    public async Task ClassificacaoTecnicaDoLaudoExibidoEhAConformidadeDoMedidor(
        string classification, Conformity expected, string label)
    {
        ClientLabResultsConsultation consultation = Consultation([
            Analysis("report-a", "test-a", "eq-87", "P-1", DateTimeOffset.Parse("2026-11-14T12:00:00Z"),
                [Gas("h2", "h2", 1m)], classification: classification)]);

        SampleHealthIndicators? indicators = await consultation.GetHealthIndicatorsAsync(
            "eq-87", null, CancellationToken.None);

        ReportConclusion report = Assert.Single(indicators!.GasReports);
        Assert.Equal(expected, report.Conformity);
        Assert.Equal(label, report.ResultLabel);
        Assert.Equal(expected, indicators.GasConformity);
        Assert.Equal(label, indicators.GasResult);
        Assert.Null(indicators.PhysicalChemicalConformity);
    }

    [Fact]
    public async Task AnaliseEscolhidaNoHistoricoDecideAConformidadeDoMedidor()
    {
        ClientAnalysis older = Analysis("report-old", "test-old", "eq-87", "P-1",
            DateTimeOffset.Parse("2026-10-01T12:00:00Z"), [Gas("h2", "h2", 1m)], classification: "nao-conforme");
        ClientAnalysis newer = Analysis("report-new", "test-new", "eq-87", "P-2",
            DateTimeOffset.Parse("2026-11-14T12:00:00Z"), [Gas("h2", "h2", 2m)], classification: "normal");
        ClientLabResultsConsultation consultation = Consultation([newer, older]);

        SampleHealthIndicators? overview = await consultation.GetHealthIndicatorsAsync(
            "eq-87", null, CancellationToken.None);
        SampleHealthIndicators? chosen = await consultation.GetHealthIndicatorsAsync(
            "eq-87", "report-old", CancellationToken.None);

        Assert.Equal(Conformity.Normal, overview!.GasConformity);
        Assert.Equal(Conformity.NonConforming, chosen!.GasConformity);
        // A escolha muda o medidor, mas a lista de laudos continua com o histórico inteiro.
        Assert.Equal(["report-new", "report-old"], chosen.GasReports.Select(report => report.Identification));
    }

    [Fact]
    public async Task CadaBlocoListaTodosOsLaudosDoTipoDoMaisRecenteParaOMaisAntigo()
    {
        ClientAnalysis gasOld = Analysis("gas-old", "test-1", "eq-87", "P-1",
            DateTimeOffset.Parse("2025-09-22T13:00:00Z"), [Gas("h2", "h2", 1m)]);
        ClientAnalysis oilOld = Analysis("oil-old", "test-2", "eq-87", "P-1",
            DateTimeOffset.Parse("2025-09-23T18:00:00Z"), [Property("water-content", "agua", 18m)]);
        ClientAnalysis gasMiddle = Analysis("gas-middle", "test-3", "eq-87", "P-2",
            DateTimeOffset.Parse("2026-03-23T13:00:00Z"), [Gas("h2", "h2", 2m)]);
        ClientAnalysis gasNew = Analysis("gas-new", "test-4", "eq-87", "P-3",
            DateTimeOffset.Parse("2026-09-21T13:00:00Z"), [Gas("h2", "h2", 3m)]);
        ClientAnalysis oilNew = Analysis("oil-new", "test-5", "eq-87", "P-3",
            DateTimeOffset.Parse("2026-09-22T18:00:00Z"), [Property("water-content", "agua", 34m)],
            classification: "alerta");
        ClientLabResultsConsultation consultation = Consultation([oilNew, gasNew, gasMiddle, oilOld, gasOld]);

        SampleHealthIndicators? indicators = await consultation.GetHealthIndicatorsAsync(
            "eq-87", null, CancellationToken.None);

        Assert.Equal(["gas-new", "gas-middle", "gas-old"], indicators!.GasReports.Select(report => report.Identification));
        Assert.Equal(["oil-new", "oil-old"], indicators.PhysicalChemicalReports.Select(report => report.Identification));
        Assert.Equal(Conformity.Warning, indicators.PhysicalChemicalConformity);
    }

    [Fact]
    public async Task AnaliseSelecionadaDeOutroEquipamentoNaoRetornaSerieGeral()
    {
        ClientAnalysis stranger = Analysis(
            "report-other", "test-other", "eq-other", "P-OTHER",
            DateTimeOffset.Parse("2026-11-14T12:00:00Z"), [Gas("h2", "h2", 1m)]);
        ClientLabResultsConsultation consultation = Consultation([], stranger);

        Assert.Null(await consultation.GetHealthIndicatorsAsync("eq-87", "report-other", CancellationToken.None));
    }

    [Fact]
    public async Task PdfNaoSeAssociaAoEquipamentoQuandoSnapshotNaoContemVinculo()
    {
        ClientReportDetail detail = new(
            Analysis("report-a", "test-a", "eq-87", "P-1", DateTimeOffset.Parse("2026-11-14T12:00:00Z"), [], includeEquipment: false),
            "/api/client/reports/report-a/file");
        FakeRepository repository = new([], reportDetail: detail);
        FakeReportDocumentRepository documents = new();
        ClientLabResultsConsultation consultation = new(repository, documents);

        Assert.Null(await consultation.GetReportFileAsync("eq-87", "report-a", CancellationToken.None));
        Assert.False(documents.FileRequested);
    }

    [Fact]
    public async Task PdfVinculadoAoEquipamentoUsaRepositorioDocumentalExistente()
    {
        ClientReportDetail detail = new(
            Analysis("report-a", "test-a", "eq-87", "P-1", DateTimeOffset.Parse("2026-11-14T12:00:00Z"), []),
            "/api/client/reports/report-a/file");
        FakeRepository repository = new([], reportDetail: detail);
        FakeReportDocumentRepository documents = new();
        ClientLabResultsConsultation consultation = new(repository, documents);

        using Stream? stream = await consultation.GetReportFileAsync("eq-87", "report-a", CancellationToken.None);

        Assert.NotNull(stream);
        Assert.True(documents.FileRequested);
    }

    private static ClientLabResultsConsultation Consultation(
        IReadOnlyList<ClientAnalysis> analyses,
        ClientAnalysis? selected = null) => new(new FakeRepository(analyses, selected), new FakeReportDocumentRepository());

    private static ClientAnalysis Analysis(
        string reportId,
        string testId,
        string equipmentId,
        string? protocol,
        DateTimeOffset publishedAt,
        IReadOnlyList<ClientMeasurement> measurements,
        bool includeEquipment = true,
        string? classification = "Classificação técnica") => new(
            reportId,
            reportId,
            testId,
            testId,
            reportId,
            new ClientCompany("company-1", "Empresa"),
            new ClientQuote("quote-1", protocol),
            new ClientSample("sample-1", "A-1", "Amostra"),
            includeEquipment ? new ClientAnalysisEquipment(equipmentId, "S-87", "TAG-87", "Transformador") : null,
            "Análise cromatográfica",
            "chromatography",
            new DateOnly(2026, 11, 13),
            publishedAt,
            publishedAt,
            classification,
            "Conclusão do snapshot",
            true,
            measurements);

    private static ClientMeasurement Gas(string code, string indicatorCode, decimal value) => new(
        code, code, "ppm", null, null, new ClientMeasurementResult.Quantity(value), indicatorCode);

    private static ClientMeasurement Property(string code, string indicatorCode, decimal value) => new(
        code, code, "ppm", "ABNT NBR 10710", "máx. 40", new ClientMeasurementResult.Quantity(value), indicatorCode);

    private sealed class FakeRepository(
        IReadOnlyList<ClientAnalysis> analyses,
        ClientAnalysis? selected = null,
        ClientReportDetail? reportDetail = null) : IClientLabResultsRepository
    {
        public Task<Page<ClientEquipment>> ListEquipmentAsync(
            EquipmentSearch? search, OverallStatus? status, PageRequest page, CancellationToken cancellationToken) =>
            Task.FromResult(Page<ClientEquipment>.Of([Equipment], page));

        public Task<IReadOnlyDictionary<OverallStatus, int>> CountEquipmentByStatusAsync(
            EquipmentSearch? search, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<OverallStatus, int>>(new Dictionary<OverallStatus, int>());

        public Task<ClientEquipment?> GetEquipmentAsync(string equipmentId, CancellationToken cancellationToken) =>
            Task.FromResult<ClientEquipment?>(equipmentId == Equipment.Id ? Equipment : null);

        public Task<Page<ClientAnalysis>?> ListAnalysesOfEquipmentAsync(
            string equipmentId, PageRequest page, CancellationToken cancellationToken) =>
            Task.FromResult<Page<ClientAnalysis>?>(equipmentId == Equipment.Id
                ? Page<ClientAnalysis>.Of(analyses, page)
                : null);

        public Task<ClientAnalysis?> GetAnalysisAsync(string reportId, CancellationToken cancellationToken) =>
            Task.FromResult(selected?.ReportId == reportId ? selected : null);

        public Task<ClientReportDetail?> GetReportDetailAsync(string reportId, CancellationToken cancellationToken) =>
            Task.FromResult(reportDetail?.Analysis.ReportId == reportId ? reportDetail : null);
    }

    private sealed class FakeReportDocumentRepository : IReportDocumentRepository
    {
        public bool FileRequested { get; private set; }

        public Task<IReadOnlyList<PublishedReport>> GetPublishedAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PublishedReport>>([]);

        public Task<QuotePublishedReports> GetPublishedOfQuoteAsync(string quoteId, CancellationToken cancellationToken) =>
            Task.FromResult(new QuotePublishedReports("P-1", "Análise", "", []));

        public Task<PublishedReportFile?> GetFileAsync(string reportId, CancellationToken cancellationToken)
        {
            FileRequested = true;
            return Task.FromResult<PublishedReportFile?>(new PublishedReportFile([0x25, 0x50, 0x44, 0x46]));
        }
    }

    private static ClientEquipment Equipment { get; } = new(
        "eq-87", "S-87", "TAG-87", "Transformador", "SE-87", 138m, "Fab", 2001, 50m, "Mineral", 1000m,
        "company-1", "Empresa", 0, null);
}
