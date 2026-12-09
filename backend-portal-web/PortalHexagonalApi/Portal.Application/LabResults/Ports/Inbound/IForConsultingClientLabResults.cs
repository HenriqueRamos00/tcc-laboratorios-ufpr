using Portal.Application.Paging;
using Portal.Application.ReportDocuments;
using Portal.Application.ReportProjection;

namespace Portal.Application.LabResults.Ports.Inbound;

/// <summary>Casos de consulta do catálogo e das análises publicadas para o cliente.</summary>
public interface IForConsultingClientLabResults
{
    Task<Page<ClientEquipment>> ListEquipmentAsync(
        EquipmentSearch? search, OverallStatus? status, PageRequest page, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<OverallStatus, int>> CountEquipmentByStatusAsync(
        EquipmentSearch? search, CancellationToken cancellationToken);

    Task<ClientEquipment?> GetEquipmentAsync(string equipmentId, CancellationToken cancellationToken);

    Task<Page<ClientAnalysis>?> ListAnalysesOfEquipmentAsync(
        string equipmentId,
        PageRequest page,
        CancellationToken cancellationToken);

    Task<ClientReportDetail?> GetReportDetailAsync(string reportId, CancellationToken cancellationToken);

    Task<Stream?> GetReportFileAsync(
        string equipmentId,
        string reportId,
        CancellationToken cancellationToken);

    Task<EquipmentReportArchive?> OpenReportArchiveAsync(
        string equipmentId,
        CancellationToken cancellationToken);

    Task<SampleHealthIndicators?> GetHealthIndicatorsAsync(
        string equipmentId,
        string? selectedAnalysisId,
        CancellationToken cancellationToken);
}
