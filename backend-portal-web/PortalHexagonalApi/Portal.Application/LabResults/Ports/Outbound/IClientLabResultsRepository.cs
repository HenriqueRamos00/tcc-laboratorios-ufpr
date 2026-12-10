using Portal.Application.Paging;
using Portal.Application.ReportProjection;

namespace Portal.Application.LabResults.Ports.Outbound;

/// <summary>
/// Leituras de equipamentos e publicações autorizadas pela fonte do cliente. A fonte aplica
/// a autorização com o Bearer encaminhado; este contrato não recebe uma empresa escolhida
/// pelo consumidor nem usa protocolo como identidade.
/// </summary>
public interface IClientLabResultsRepository
{
    /// <summary>
    /// Com <paramref name="status"/>, a fonte filtra pela situação antes de paginar, para o
    /// total da página falar só dos equipamentos naquela situação.
    /// </summary>
    Task<Page<ClientEquipment>> ListEquipmentAsync(
        EquipmentSearch? search, OverallStatus? status, PageRequest page, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<OverallStatus, int>> CountEquipmentByStatusAsync(
        EquipmentSearch? search, CancellationToken cancellationToken);

    Task<ClientEquipment?> GetEquipmentAsync(string equipmentId, CancellationToken cancellationToken);

    Task<Page<ClientAnalysis>?> ListAnalysesOfEquipmentAsync(
        string equipmentId,
        PageRequest page,
        CancellationToken cancellationToken);

    Task<ClientAnalysis?> GetAnalysisAsync(string reportId, CancellationToken cancellationToken);

    Task<ClientReportDetail?> GetReportDetailAsync(string reportId, CancellationToken cancellationToken);
}
