using Portal.Domain.Reports;

namespace Portal.Application.ReportDocuments;

public sealed record LabReport(
    Guid Id,
    string? Identification,
    string? RequestNumber,
    string? QuoteCode,
    string? SampleId,
    string? Laboratory,
    string? Client,
    ReportSituation? Situation,
    DateTime? ScheduledDate,
    DateTime? IssueDate,
    DateTime? PublicationDate,
    bool HasSignedDocument);
