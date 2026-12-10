using Portal.Application.Paging;
using Portal.Application.ReportDocuments;
using Portal.Application.ReportDocuments.Ports.Outbound;
using Portal.Application.Visibility;

namespace Portal.Adapters.ReportDocuments;

public sealed class NullReportIssueRepository : IReportIssueRepository
{
    public Task<SignedReportDocument?> GetSignedDocumentOfAsync(
        CompanyScope scope,
        string reportIdentification,
        CancellationToken cancellationToken)
    {
        return Task.FromResult<SignedReportDocument?>(null);
    }

    public Task<IReadOnlySet<string>> GetIdentificationsWithSignedDocumentAsync(
        CompanyScope scope,
        IReadOnlyCollection<string> reportIdentifications,
        CancellationToken cancellationToken)
    {
        return Task.FromResult<IReadOnlySet<string>>(new HashSet<string>(StringComparer.Ordinal));
    }

    public Task<IReadOnlyList<ReportReading>> ReadReportsAsync(
        CompanyScope scope,
        IReadOnlyList<string> reportIdentifications,
        CancellationToken cancellationToken)
    {
        return Task.FromResult<IReadOnlyList<ReportReading>>([]);
    }

    public Task<Page<LabReport>> ListReportsAsync(
        CompanyScope scope,
        string? quoteCode,
        string? laboratory,
        PageRequest page,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(Page<LabReport>.Empty(page));
    }

    public Task<IReadOnlyList<string>> ListLaboratoriesAsync(
        CompanyScope scope,
        CancellationToken cancellationToken)
    {
        return Task.FromResult<IReadOnlyList<string>>([]);
    }

    public Task<SignedReportDocument?> GetSignedDocumentOfReportAsync(
        CompanyScope scope,
        Guid reportId,
        CancellationToken cancellationToken)
    {
        return Task.FromResult<SignedReportDocument?>(null);
    }
}
