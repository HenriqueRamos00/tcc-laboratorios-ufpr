using Portal.Application.Visibility;

namespace Portal.Application.ReportDocuments.Ports.Inbound;

public interface IForArchivingEquipmentReports
{
    Task<EquipmentReportArchive?> OpenArchiveAsync(
        CompanyScope scope,
        string equipmentKey,
        CancellationToken cancellationToken);
}
