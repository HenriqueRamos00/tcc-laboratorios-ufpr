using Portal.Application.LabResults;
using Portal.Application.Paging;
using Portal.Application.Visibility;

namespace Portal.Application.ReportProjection.Ports.Inbound;

public interface IForConsultingEquipmentStatus
{
    Task<Page<EquipmentStatus>> ListAsync(
        CompanyScope scope,
        OverallStatus status,
        EquipmentSearch? search,
        PageRequest page,
        CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<OverallStatus, int>> CountAsync(
        CompanyScope scope,
        EquipmentSearch? search,
        CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<string, EquipmentStatus>> OfEquipmentAsync(
        CompanyScope scope,
        IReadOnlyCollection<string> equipmentKeys,
        CancellationToken cancellationToken);
}
