using Portal.Application.ReportDocuments;

namespace Portal.Application.ReportProjection.Ports.Outbound;

public interface ISignedReportSource
{
    Task<IReadOnlyList<SignedReportPointer>> NextSignedReportsAsync(
        string cnpj,
        DateTime? fromIssueDate,
        SignedReportCursor? after,
        int top,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<CompanyProtocol>> GetProtocolsOfCompanyAsync(
        string cnpj,
        CancellationToken cancellationToken);

    Task<SignedReportFindings> ReadAsync(Guid signedFileId, CancellationToken cancellationToken);
}
