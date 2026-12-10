using Portal.Application.Paging;
using Portal.Application.Visibility;

namespace Portal.Application.ReportDocuments.Ports.Inbound;

public interface IForConsultingReports
{
    Task<Page<LabReport>> ListReportsAsync(
        CompanyScope scope,
        string? quoteCode,
        string? laboratory,
        PageRequest page,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<string>> ListLaboratoriesAsync(
        CompanyScope scope,
        CancellationToken cancellationToken);

    Task<SignedReportDocument?> GetSignedDocumentAsync(
        CompanyScope scope,
        Guid reportId,
        CancellationToken cancellationToken);
}
