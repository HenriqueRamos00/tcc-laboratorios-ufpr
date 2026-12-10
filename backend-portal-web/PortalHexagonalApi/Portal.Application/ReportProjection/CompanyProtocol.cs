using Portal.Application.LabResults;

namespace Portal.Application.ReportProjection;

public sealed record CompanyProtocol(
    string ProtocoloLactec,
    string Identification,
    string? SerialNumber,
    string Company,
    DateTime IssueDate,
    DateTime AnalysisEndDate,
    IReadOnlyList<ProtocolReport> Reports);
