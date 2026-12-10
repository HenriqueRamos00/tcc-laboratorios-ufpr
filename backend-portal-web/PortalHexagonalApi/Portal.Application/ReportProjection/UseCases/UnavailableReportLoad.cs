using Portal.Application.ReportProjection.Ports.Inbound;
using Portal.Application.Visibility;

namespace Portal.Application.ReportProjection.UseCases;

public sealed class UnavailableReportLoad : IReportLoad
{
    private static readonly ReportLoadResult NothingDone = new(0, 0, 0, []);

    public bool IsAvailable => false;

    public Task<bool> IsDueAtStartupAsync(
        DateTime startOfTodayUtc,
        bool pastTheDailyTime,
        CancellationToken cancellationToken) =>
        Task.FromResult(false);

    public Task<ReportLoadResult> RunDailyAsync(CancellationToken cancellationToken) =>
        Task.FromResult(NothingDone);

    public IReadOnlyList<string> RequestEquipment(CompanyScope scope, string equipmentKey, string userKey) => [];

    public Task<IReadOnlyList<string>> RequestVisibleAsync(
        CompanyScope scope,
        IReadOnlyCollection<string> equipmentKeys,
        string userKey,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>([]);

    public Task<RefreshProgress> RequestAllAsync(
        CompanyScope scope,
        string userKey,
        CancellationToken cancellationToken) =>
        Task.FromResult(RefreshProgress.Idle);

    public RefreshProgress ProgressOf(string userKey) => RefreshProgress.Idle;

    public Task<ServedWork?> ServeNextAsync(CancellationToken cancellationToken) =>
        Task.FromResult<ServedWork?>(null);
}
