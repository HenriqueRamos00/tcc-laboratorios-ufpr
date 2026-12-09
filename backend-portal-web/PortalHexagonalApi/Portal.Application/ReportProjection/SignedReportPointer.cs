namespace Portal.Application.ReportProjection;

public sealed record SignedReportPointer(
    Guid ReportId,
    string Identification,
    DateTime IssueDate,
    Guid SignedFileId);

public sealed record SignedReportCursor(DateTime IssueDate, Guid ReportId);
