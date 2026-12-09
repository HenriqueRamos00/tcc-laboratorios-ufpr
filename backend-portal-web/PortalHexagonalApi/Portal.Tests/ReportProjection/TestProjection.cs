using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

using Portal.Adapters.PortalStore;
using Portal.Application.ReportDocuments.Ports.Outbound;
using Portal.Application.ReportProjection;
using Portal.Application.ReportProjection.Ports.Outbound;

namespace Portal.Tests.ReportProjection;

internal static class TestProjection
{
    public static EquipmentProjection Of(IReportIssueRepository reports)
    {
        return new EquipmentProjection(new NotConnectedReportProjectionStore(), reports, TimeProvider.System);
    }
}

internal sealed class ProjectionTestStore : IDisposable
{
    private readonly string _connectionString =
        $"Data Source=projecao-{Guid.NewGuid():N};Mode=Memory;Cache=Shared;Pooling=False";

    private readonly SqliteConnection _connection;

    public ProjectionTestStore()
    {
        _connection = new SqliteConnection(_connectionString);
        _connection.Open();
        using PortalStoreDbContext database = Context();
        database.Database.EnsureCreated();
    }

    public string ConnectionString => _connectionString;

    public SqliteConnection Connection => _connection;

    public PortalStoreDbContext Context() =>
        new(new DbContextOptionsBuilder<PortalStoreDbContext>().UseSqlite(_connectionString).Options);

    public SqlServerReportProjectionStore Store() => new(Context());

    public void Activate(string cnpj, bool active = true)
    {
        using PortalStoreDbContext database = Context();
        database.LoadScopes.Add(new LoadScopeRow { Cnpj = cnpj, Active = active });
        database.SaveChanges();
    }

    public LoadScopeRow ScopeOf(string cnpj)
    {
        using PortalStoreDbContext database = Context();

        return database.LoadScopes.AsNoTracking().Single(row => row.Cnpj == cnpj);
    }

    public List<ReportReadingRow> Readings()
    {
        using PortalStoreDbContext database = Context();

        return [.. database.ReportReadings.AsNoTracking().Include(row => row.Sections).OrderBy(row => row.Identification)];
    }

    public List<EquipmentStatusRow> Statuses()
    {
        using PortalStoreDbContext database = Context();

        return [.. database.EquipmentStatuses.AsNoTracking().OrderBy(row => row.EquipmentKey)];
    }

    public void ForgetStatuses(string cnpj)
    {
        using PortalStoreDbContext database = Context();
        database.EquipmentStatuses.RemoveRange(database.EquipmentStatuses.Where(row => row.Cnpj == cnpj));
        database.SaveChanges();
    }

    public void Dispose() => _connection.Dispose();
}

internal sealed class MovableTime(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan span) => _now += span;
}

internal sealed record RefreshedEquipment(
    string EquipmentKey,
    OverallStatus? Overall,
    bool Failed,
    string UserKeys,
    string Cnpjs);

internal sealed class RecordedNotifier : IEquipmentRefreshNotifier
{
    public List<RefreshedEquipment> Refreshed { get; } = [];

    public List<EquipmentRefreshedNotice> Notices { get; } = [];

    public List<(string UserKey, RefreshProgress Progress)> Progress { get; } = [];

    public List<(string UserKey, LoadFinishedNotice Notice)> Ended { get; } = [];

    public Action<RefreshedEquipment>? OnRefreshed { get; set; }

    public void EquipmentRefreshed(EquipmentRefreshedNotice notice)
    {
        RefreshedEquipment refreshed = new(
            notice.EquipmentKey,
            notice.Status?.Overall,
            notice.Failed,
            string.Join(',', notice.UserKeys.Order(StringComparer.Ordinal)),
            string.Join(',', notice.Cnpjs.Order(StringComparer.Ordinal)));

        Notices.Add(notice);
        Refreshed.Add(refreshed);
        OnRefreshed?.Invoke(refreshed);
    }

    public void Advanced(string userKey, RefreshProgress progress) => Progress.Add((userKey, progress));

    public void Finished(string userKey, LoadFinishedNotice notice) => Ended.Add((userKey, notice));
}
