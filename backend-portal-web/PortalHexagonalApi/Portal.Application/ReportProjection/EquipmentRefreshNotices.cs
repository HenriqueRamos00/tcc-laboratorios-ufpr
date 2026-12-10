namespace Portal.Application.ReportProjection;

public sealed record LoadFinishedNotice(string Status, DateTime At, int Done, int Total, int ReportsRead)
{
    public const string Succeeded = "success";
    public const string Failed = "failure";
}

public sealed record EquipmentRefreshedNotice(
    string EquipmentKey,
    EquipmentStatus? Status,
    OverallStatus? Previous,
    bool Failed,
    IReadOnlySet<string> UserKeys,
    IReadOnlySet<string> Cnpjs);
