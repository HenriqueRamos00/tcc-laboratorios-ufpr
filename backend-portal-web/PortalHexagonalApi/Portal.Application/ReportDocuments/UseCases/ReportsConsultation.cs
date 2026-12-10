using Portal.Application.Paging;
using Portal.Application.ReportDocuments.Ports.Inbound;
using Portal.Application.ReportDocuments.Ports.Outbound;
using Portal.Application.Visibility;

namespace Portal.Application.ReportDocuments.UseCases;

public sealed class ReportsConsultation : IForConsultingReports
{
    private readonly IReportIssueRepository _reportIssues;

    public ReportsConsultation(IReportIssueRepository reportIssues)
    {
        _reportIssues = reportIssues;
    }

    public Task<Page<LabReport>> ListReportsAsync(
        CompanyScope scope,
        string? quoteCode,
        string? laboratory,
        PageRequest page,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(page);

        return _reportIssues.ListReportsAsync(
            scope,
            string.IsNullOrWhiteSpace(quoteCode) ? null : quoteCode.Trim(),
            LaboratoryName.Stated(laboratory),
            page,
            cancellationToken);
    }

    public Task<IReadOnlyList<string>> ListLaboratoriesAsync(
        CompanyScope scope,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);

        return _reportIssues.ListLaboratoriesAsync(scope, cancellationToken);
    }

    public Task<SignedReportDocument?> GetSignedDocumentAsync(
        CompanyScope scope,
        Guid reportId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);

        return reportId == Guid.Empty
            ? Task.FromResult<SignedReportDocument?>(null)
            : _reportIssues.GetSignedDocumentOfReportAsync(scope, reportId, cancellationToken);
    }
}
