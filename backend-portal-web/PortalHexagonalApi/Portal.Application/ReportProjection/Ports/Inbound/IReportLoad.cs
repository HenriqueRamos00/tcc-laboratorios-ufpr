using Portal.Application.Visibility;

namespace Portal.Application.ReportProjection.Ports.Inbound;

public interface IReportLoad
{
    bool IsAvailable { get; }

    Task<bool> IsDueAtStartupAsync(DateTime startOfTodayUtc, bool pastTheDailyTime, CancellationToken cancellationToken);

    Task<ReportLoadResult> RunDailyAsync(CancellationToken cancellationToken);

    IReadOnlyList<string> RequestEquipment(CompanyScope scope, string equipmentKey, string userKey);

    Task<IReadOnlyList<string>> RequestVisibleAsync(
        CompanyScope scope,
        IReadOnlyCollection<string> equipmentKeys,
        string userKey,
        CancellationToken cancellationToken);

    Task<RefreshProgress> RequestAllAsync(CompanyScope scope, string userKey, CancellationToken cancellationToken);

    RefreshProgress ProgressOf(string userKey);

    Task<ServedWork?> ServeNextAsync(CancellationToken cancellationToken);
}
