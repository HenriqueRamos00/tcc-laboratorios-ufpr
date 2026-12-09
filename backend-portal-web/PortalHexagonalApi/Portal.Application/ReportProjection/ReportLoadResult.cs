namespace Portal.Application.ReportProjection;

public sealed record ReportLoadResult(
    int ReportsRead,
    int ReportsUnreadable,
    int EquipmentUpdated,
    IReadOnlyList<string> Problems)
{
    public bool Success => Problems.Count == 0;
}

public sealed record ServedWork(ReportLoadResult Result, bool Daily);
