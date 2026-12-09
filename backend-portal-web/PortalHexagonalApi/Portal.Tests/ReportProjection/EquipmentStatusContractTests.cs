using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Portal.Adapters.PortalStore;
using Portal.Adapters.ReportDocuments;
using Portal.Api.LabResults;
using Portal.Api.RealTime;
using Portal.Application.ReportProjection;
using Portal.Application.ReportProjection.Ports.Inbound;
using Portal.Application.ReportProjection.Ports.Outbound;
using Portal.Application.ReportProjection.UseCases;
using Portal.Tests.Authentication;
using Portal.Tests.AutoLab;
using Portal.Tests.LabResults;
using Portal.Tests.ReportDocuments;

using Xunit;

namespace Portal.Tests.ReportProjection;

public sealed class PortalWithProjection : WebApplicationFactory<Program>
{
    public const string Red = "LACTEC-00001/2026";
    public const string Green = "LACTEC-00002/2026";

    private readonly AutoLabTestDatabase _autoLab = new();
    private readonly ProjectionTestStore _store = new();

    public PortalWithProjection()
    {
        _autoLab.AddTestRow("01/2026-001", "571289", TestCompanies.Energy, new DateTime(2026, 9, 20), Red);
        _autoLab.AddTestRow("02/2026-001", "TR-2", TestCompanies.Energy, new DateTime(2026, 9, 21), Green);
        _autoLab.AddTestRow("09/2026-001", "DX-1", TestCompanies.Distributor, new DateTime(2026, 9, 23), "LACTEC-00009/2026");

        _autoLab.AddReportIssue(
            Red,
            _autoLab.AddFile("vermelho.pdf", SyntheticReportPdf.Of("Descarga elétrica", null, gasFill: CellFill.Red)),
            published: new DateTime(2026, 9, 24));
        _autoLab.AddReportIssue(
            Green,
            _autoLab.AddFile("verde.pdf", SyntheticReportPdf.Of("NORMAL", null, gasFill: CellFill.Green)),
            published: new DateTime(2026, 9, 25));
    }

    internal ProjectionTestStore Store => _store;

    internal async Task WaitForAsync(Func<bool> reached)
    {
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(20));

        while (!reached()) await Task.Delay(50, limit.Token);
    }

    internal Task WaitForTheQueueAsync()
    {
        EquipmentRefreshQueue queue = Services.GetRequiredService<EquipmentRefreshQueue>();

        return WaitForAsync(() => queue.Waiting.Count == 0 && !queue.IsOccupied);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSampleAutoLab(_autoLab);
        builder.UseLactecSessions();
        builder.UseSetting("ReportLoad:PauseBetweenPdfsMilliseconds", "0");

        builder.ConfigureTestServices(services =>
        {
            services.AddDbContext<PortalStoreDbContext>(options => options.UseSqlite(_store.ConnectionString));
            services.AddScoped<IReportProjectionStore, SqlServerReportProjectionStore>();
            services.AddScoped<ISignedReportSource, AutoLabSignedReportSource>();
            services.AddScoped<IReportLoad, ReportLoad>();
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (!disposing) return;

        _autoLab.Dispose();
        _store.Dispose();
    }
}

public sealed class EquipmentStatusContractTests : IClassFixture<PortalWithProjection>
{
    private readonly PortalWithProjection _portal;

    public EquipmentStatusContractTests(PortalWithProjection portal)
    {
        _portal = portal;
    }

    [Fact]
    public async Task TheWholeWalkFromTheButtonToTheBadgeAndTheFilter()
    {
        using HttpClient client = _portal.CreateClientOf(TestCompanies.EnergyCnpj);
        string equipment = OpaqueIdentifier.Encode("571289");

        JsonArray before = await ListAsync(client, "/api/equipments");
        Assert.Equal(2, before.Count);
        Assert.Null(RowOf(before, equipment)["status"]);
        Assert.Equal(HttpStatusCode.NoContent, (await client.GetAsync($"/api/equipments/{equipment}/status")).StatusCode);

        HttpResponseMessage refreshed = await client.PostAsync($"/api/equipments/{equipment}/status/refresh", null);

        Assert.Equal(HttpStatusCode.Accepted, refreshed.StatusCode);
        JsonObject body = JsonNode.Parse(await refreshed.Content.ReadAsStringAsync())!.AsObject();
        Assert.Equal(["accepted", "pending"], body.Select(pair => pair.Key).Order());
        Assert.Equal(1, (int)body["accepted"]!);
        Assert.Equal([equipment], body["pending"]!.AsArray().Select(id => (string?)id));

        await _portal.WaitForAsync(() => _portal.Store.Statuses().Any(row => row.EquipmentKey == "571289"));

        JsonObject status = RowOf(await ListAsync(client, "/api/equipments"), equipment)["status"]!.AsObject();
        Assert.Equal(
            ["chromatography", "lastReportDate", "overall", "physicalChemical", "sortKey", "updatedAt"],
            status.Select(pair => pair.Key).Order());
        Assert.Equal("nao-conforme", (string?)status["overall"]);
        Assert.Equal("nao-conforme", (string?)status["chromatography"]!["conformity"]);
        Assert.Equal("Descarga elétrica", (string?)status["chromatography"]!["resultLabel"]);
        Assert.Null(status["physicalChemical"]);
        Assert.Equal("2026-09-24", (string?)status["lastReportDate"]);

        JsonObject alone = JsonNode.Parse(
            await client.GetStringAsync($"/api/equipments/{equipment}/status"))!.AsObject();
        Assert.Equal("nao-conforme", (string?)alone["overall"]);

        HttpResponseMessage filtered = await client.GetAsync("/api/equipments?status=nao-conforme&page=1&pageSize=10");
        JsonArray rows = JsonNode.Parse(await filtered.Content.ReadAsStringAsync())!.AsArray();

        Assert.Equal("1", string.Join(",", filtered.Headers.GetValues(PageQuery.TotalCountHeader)));
        JsonObject row = Assert.Single(rows)!.AsObject();
        Assert.Equal(equipment, (string?)row["id"]);
        Assert.Equal("571289", (string?)row["serialNumber"]);
        Assert.Equal(PortalWithProjection.Red, (string?)row["identification"]);
        Assert.Equal(1, (int)row["reportCount"]!);
        Assert.Equal("nao-conforme", (string?)row["status"]!["overall"]);
        Assert.Empty(await ListAsync(client, "/api/equipments?status=alerta"));
        Assert.Empty(await ListAsync(client, "/api/equipments?status=nao-conforme&search=nada"));
    }

    [Fact]
    public async Task AnotherCompanyNeitherRefreshesNorSeesTheStatusOfTheEquipment()
    {
        using HttpClient owner = _portal.CreateClientOf(TestCompanies.EnergyCnpj);
        using HttpClient stranger = _portal.CreateClientOf(TestCompanies.DistributorCnpj);
        string equipment = OpaqueIdentifier.Encode("TR-2");

        HttpResponseMessage refused = await stranger.PostAsync($"/api/equipments/{equipment}/status/refresh", null);

        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        Assert.DoesNotContain(_portal.Store.Statuses(), row => row.EquipmentKey == "TR-2");

        Assert.Equal(
            HttpStatusCode.Accepted,
            (await owner.PostAsync($"/api/equipments/{equipment}/status/refresh", null)).StatusCode);
        await _portal.WaitForAsync(() => _portal.Store.Statuses().Any(row => row.EquipmentKey == "TR-2"));

        Assert.Equal(HttpStatusCode.NoContent, (await stranger.GetAsync($"/api/equipments/{equipment}/status")).StatusCode);
        Assert.Empty(await ListAsync(stranger, "/api/equipments?status=normal"));
        Assert.Single(await ListAsync(owner, "/api/equipments?status=normal"));
    }

    [Fact]
    public async Task TheRefreshNeedsASessionAndAReadableIdentifier()
    {
        using HttpClient anonymous = _portal.CreateClientWithToken(null);
        using HttpClient client = _portal.CreateClientOf(TestCompanies.EnergyCnpj);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await anonymous.PostAsync($"/api/equipments/{OpaqueIdentifier.Encode("571289")}/status/refresh", null)).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsync("/api/equipments/***/status/refresh", null)).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await client.PostAsync($"/api/equipments/{OpaqueIdentifier.Encode("nao-existe")}/status/refresh", null)).StatusCode);
    }

    [Fact]
    public async Task AnUnknownStatusIsRefusedBeforeAnyQuery()
    {
        using HttpClient client = _portal.CreateClientOf(TestCompanies.EnergyCnpj);

        HttpResponseMessage response = await client.GetAsync("/api/equipments?status=vermelho");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("invalid-equipment-status", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhoIsWaitingReceivesTheEndOfTheRoundAndNobodyElseDoes()
    {
        using HttpClient client = _portal.CreateClientOf(TestCompanies.EnergyCnpj);
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(20));

        using HttpResponseMessage response = await client.GetAsync(
            "/api/events", HttpCompletionOption.ResponseHeadersRead, limit.Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);

        InMemoryRealTimeChannel channel = _portal.Services.GetRequiredService<InMemoryRealTimeChannel>();
        channel.Publish("carga.concluida", """{"status":"success","reportsRead":0}""", new HashSet<string> { "outra-pessoa" });
        channel.Publish("carga.concluida", """{"status":"success","reportsRead":7}""", new HashSet<string> { "42" });

        using StreamReader reader = new(await response.Content.ReadAsStreamAsync(limit.Token));
        List<string> lines = [];

        while (!lines.Any(line => line.Contains("\"reportsRead\":7", StringComparison.Ordinal))
            && await reader.ReadLineAsync(limit.Token) is string line)
        {
            if (line.Length > 0) lines.Add(line);
        }

        Assert.Equal("event: ping", lines[0]);

        Assert.Contains("event: carga.concluida", lines);
        Assert.Contains("""data: {"status":"success","reportsRead":7}""", lines);
        Assert.DoesNotContain(lines, line => line.Contains("\"reportsRead\":0", StringComparison.Ordinal));
    }

    private static async Task<JsonArray> ListAsync(HttpClient client, string route)
    {
        HttpResponseMessage response = await client.GetAsync(route);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsArray();
    }

    private static JsonObject RowOf(JsonArray list, string id)
    {
        return list.Single(row => (string?)row!["id"] == id)!.AsObject();
    }
}

public sealed class EquipmentStatusBatchContractTests : IClassFixture<PortalWithProjection>
{
    private readonly PortalWithProjection _portal;

    public EquipmentStatusBatchContractTests(PortalWithProjection portal)
    {
        _portal = portal;
    }

    [Fact]
    public async Task TheVisibleEquipmentIsAcceptedAndProjectedBehindTheAnswer()
    {
        using HttpClient client = _portal.CreateClientOf(TestCompanies.DistributorCnpj);
        string own = OpaqueIdentifier.Encode("DX-1");
        string foreign = OpaqueIdentifier.Encode("TR-2");

        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/equipments/status/refresh", new { ids = new[] { own, foreign } });

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        JsonObject body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsObject();
        Assert.Equal(["accepted", "pending"], body.Select(pair => pair.Key).Order());
        Assert.Equal(2, (int)body["accepted"]!);
        Assert.Equal([own, foreign], body["pending"]!.AsArray().Select(id => (string?)id));

        await _portal.WaitForAsync(() => _portal.Store.Statuses().Any(row => row.EquipmentKey == "DX-1"));
        await _portal.WaitForTheQueueAsync();

        Assert.DoesNotContain(_portal.Store.Statuses(), row => row.Cnpj != TestCompanies.DistributorCnpj
            && row.EquipmentKey == "DX-1");
        Assert.DoesNotContain(_portal.Store.Statuses(), row => row.Cnpj == TestCompanies.DistributorCnpj
            && row.EquipmentKey == "TR-2");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/equipments/{own}/status")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.GetAsync($"/api/equipments/{foreign}/status")).StatusCode);

        HttpResponseMessage repeated = await client.PostAsJsonAsync(
            "/api/equipments/status/refresh", new { ids = new[] { own } });

        Assert.Equal(HttpStatusCode.Accepted, repeated.StatusCode);
        JsonObject nothing = JsonNode.Parse(await repeated.Content.ReadAsStringAsync())!.AsObject();
        Assert.Equal(0, (int)nothing["accepted"]!);
        Assert.Empty(nothing["pending"]!.AsArray());
    }

    [Fact]
    public async Task WhoHasTheCompanyInTheSessionReceivesEachEquipmentAsItIsRead()
    {
        using HttpClient asking = _portal.CreateClientOf(TestCompanies.EnergyCnpj);
        using HttpClient watching = _portal.CreateClientOf(TestCompanies.EnergyCnpj, TestCompanies.DistributorCnpj);
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(20));
        string equipment = OpaqueIdentifier.Encode("TR-2");

        using HttpResponseMessage ofTheCompany = await watching.GetAsync(
            "/api/events", HttpCompletionOption.ResponseHeadersRead, limit.Token);
        using StreamReader reader = new(await ofTheCompany.Content.ReadAsStreamAsync(limit.Token));
        Assert.Equal("event: ping", await reader.ReadLineAsync(limit.Token));

        await _portal.WaitForTheQueueAsync();
        _portal.Store.ForgetStatuses(TestCompanies.EnergyCnpj);

        HttpResponseMessage accepted = await asking.PostAsync($"/api/equipments/{equipment}/status/refresh", null);

        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);

        JsonObject data = await NextRefreshedAsync(reader, limit.Token, equipment);

        Assert.Equal(["current", "failed", "id", "previous", "row"], data.Select(pair => pair.Key).Order());
        Assert.Equal(equipment, (string?)data["id"]);
        Assert.False((bool)data["failed"]!);
        Assert.Null(data["previous"]);
        Assert.Equal("normal", (string?)data["current"]);

        await _portal.WaitForTheQueueAsync();

        JsonArray listed = JsonNode.Parse(
            await asking.GetStringAsync("/api/equipments?status=normal&page=1&pageSize=10"))!.AsArray();

        Assert.True(JsonNode.DeepEquals(Assert.Single(listed), data["row"]));
        Assert.Equal(
            ["chromatography", "lastReportDate", "overall", "physicalChemical", "sortKey", "updatedAt"],
            data["row"]!["status"]!.AsObject().Select(pair => pair.Key).Order());
        Assert.Equal("normal", (string?)data["row"]!["status"]!["overall"]);

        Assert.Equal(
            HttpStatusCode.Accepted,
            (await asking.PostAsync($"/api/equipments/{equipment}/status/refresh", null)).StatusCode);

        JsonObject again = await NextRefreshedAsync(reader, limit.Token, equipment);

        Assert.Equal(("normal", "normal"), ((string?)again["previous"], (string?)again["current"]));

        await _portal.WaitForTheQueueAsync();
    }

    [Fact]
    public async Task AnEquipmentThatCannotBeReadIsToldAsFailedWithoutRowAndWithoutStatus()
    {
        using HttpClient client = _portal.CreateClientOf(TestCompanies.DistributorCnpj);
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(20));
        string unknown = OpaqueIdentifier.Encode("NAO-EXISTE");

        using HttpResponseMessage events = await client.GetAsync(
            "/api/events", HttpCompletionOption.ResponseHeadersRead, limit.Token);
        using StreamReader reader = new(await events.Content.ReadAsStreamAsync(limit.Token));
        Assert.Equal("event: ping", await reader.ReadLineAsync(limit.Token));

        HttpResponseMessage accepted = await client.PostAsJsonAsync(
            "/api/equipments/status/refresh", new { ids = new[] { unknown } });

        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);

        JsonObject data = await NextRefreshedAsync(reader, limit.Token, unknown);

        Assert.Equal(["current", "failed", "id", "previous", "row"], data.Select(pair => pair.Key).Order());
        Assert.True((bool)data["failed"]!);
        Assert.Null(data["previous"]);
        Assert.Null(data["current"]);
        Assert.Null(data["row"]);

        await _portal.WaitForTheQueueAsync();
    }

    private static async Task<JsonObject> NextRefreshedAsync(
        StreamReader reader,
        CancellationToken cancellationToken,
        string? id = null)
    {
        bool refreshed = false;

        while (await reader.ReadLineAsync(cancellationToken) is string line)
        {
            if (line.StartsWith("event: ", StringComparison.Ordinal))
            {
                refreshed = line == "event: equipamento.atualizado";
                continue;
            }

            if (!refreshed || !line.StartsWith("data: ", StringComparison.Ordinal)) continue;

            JsonObject data = JsonNode.Parse(line["data: ".Length..])!.AsObject();

            if (id is null || (string?)data["id"] == id) return data;
        }

        throw new InvalidOperationException("O canal fechou antes do aviso do equipamento.");
    }

    [Fact]
    public async Task TheBatchHasACeilingAndNeedsReadableIdentifiersAndASession()
    {
        using HttpClient anonymous = _portal.CreateClientWithToken(null);
        using HttpClient client = _portal.CreateClientOf(TestCompanies.DistributorCnpj);
        string[] tooMany = [.. Enumerable.Range(0, 101).Select(index => OpaqueIdentifier.Encode($"EQ-{index}"))];

        HttpResponseMessage over = await client.PostAsJsonAsync("/api/equipments/status/refresh", new { ids = tooMany });
        HttpResponseMessage empty = await client.PostAsJsonAsync(
            "/api/equipments/status/refresh", new { ids = Array.Empty<string>() });
        HttpResponseMessage unreadable = await client.PostAsJsonAsync(
            "/api/equipments/status/refresh", new { ids = new[] { "***" } });

        Assert.Equal(HttpStatusCode.BadRequest, over.StatusCode);
        Assert.Contains("too-many-equipment", await over.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unreadable.StatusCode);
        Assert.Contains("invalid-identifier", await unreadable.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await anonymous.PostAsJsonAsync("/api/equipments/status/refresh", new { ids = tooMany })).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await anonymous.PostAsync("/api/equipments/status/sync", null)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await anonymous.GetAsync("/api/equipments/status/sync")).StatusCode);
    }

    [Fact]
    public async Task TheRestOfTheClientIsAcceptedAndLoadedOnlyForTheCompaniesOfTheSession()
    {
        using HttpClient client = _portal.CreateClientOf(TestCompanies.EnergyCnpj);

        await _portal.WaitForTheQueueAsync();
        _portal.Store.ForgetStatuses(TestCompanies.EnergyCnpj);

        HttpResponseMessage response = await client.PostAsync("/api/equipments/status/sync", null);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        JsonObject body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsObject();
        Assert.Equal(["done", "running", "total"], body.Select(pair => pair.Key).Order());
        Assert.True((bool)body["running"]!);
        Assert.Equal(2, (int)body["total"]!);

        await _portal.WaitForAsync(() => _portal.Store.Statuses().Count(row => row.Cnpj == TestCompanies.EnergyCnpj) == 2);
        await _portal.WaitForTheQueueAsync();

        JsonObject afterwards = JsonNode.Parse(
            await client.GetStringAsync("/api/equipments/status/sync"))!.AsObject();
        Assert.Equal(["done", "running", "total"], afterwards.Select(pair => pair.Key).Order());
        Assert.False((bool)afterwards["running"]!);
        Assert.Equal(0, (int)afterwards["total"]!);

        Assert.Equal(
            [("571289", "nao-conforme"), ("TR-2", "normal")],
            _portal.Store.Statuses()
                .Where(row => row.Cnpj == TestCompanies.EnergyCnpj)
                .Select(row => (row.EquipmentKey, row.OverallStatus)));
        Assert.All(_portal.Store.Readings(), row => Assert.Equal(TestCompanies.EnergyCnpj, row.Cnpj));

        HttpResponseMessage repeated = await client.PostAsync("/api/equipments/status/sync", null);

        Assert.Equal(HttpStatusCode.Accepted, repeated.StatusCode);
        JsonObject nothing = JsonNode.Parse(await repeated.Content.ReadAsStringAsync())!.AsObject();
        Assert.False((bool)nothing["running"]!);
        Assert.Equal(0, (int)nothing["total"]!);
        Assert.Empty(_portal.Services.GetRequiredService<EquipmentRefreshQueue>().Waiting);
    }

    [Fact]
    public async Task AFullQueueAnswersThatItIsBusyInsteadOfGrowing()
    {
        using WebApplicationFactory<Program> small = _portal.WithWebHostBuilder(
            builder => builder.UseSetting("ReportLoad:MaxQueuedEquipment", "1"));
        using HttpClient client = small.CreateClientOf(TestCompanies.EnergyCnpj);
        EquipmentRefreshQueue queue = small.Services.GetRequiredService<EquipmentRefreshQueue>();
        string equipment = OpaqueIdentifier.Encode("571289");

        Assert.True(queue.TryOccupy());

        try
        {
            queue.EnqueueFirst("0", TestCompanies.ScopeOf(TestCompanies.Distributor), ["EQ-0"], onlyIfMissing: true);

            HttpResponseMessage one = await client.PostAsync($"/api/equipments/{equipment}/status/refresh", null);
            HttpResponseMessage page = await client.PostAsJsonAsync(
                "/api/equipments/status/refresh", new { ids = new[] { OpaqueIdentifier.Encode("EQ-1") } });

            Assert.Equal(HttpStatusCode.ServiceUnavailable, one.StatusCode);
            Assert.Contains("equipment-refresh-queue-full", await one.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, page.StatusCode);
            Assert.Equal(["EQ-0"], queue.Waiting);
        }
        finally
        {
            queue.Leave();
        }
    }
}

public sealed class EquipmentStatusWithoutProjectionTests : IClassFixture<RunningPortal>
{
    private readonly RunningPortal _portal;

    public EquipmentStatusWithoutProjectionTests(RunningPortal portal)
    {
        _portal = portal;
    }

    [Fact]
    public async Task WithoutThePortalStoreTheRefreshDoesNotExistAndTheListKeepsWorking()
    {
        using HttpClient client = _portal.CreateClient();
        string equipment = OpaqueIdentifier.Encode("571289");

        HttpResponseMessage refresh = await client.PostAsync($"/api/equipments/{equipment}/status/refresh", null);

        Assert.Equal(HttpStatusCode.NotFound, refresh.StatusCode);
        Assert.Contains("equipment-status-unavailable", await refresh.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        HttpResponseMessage batch = await client.PostAsJsonAsync(
            "/api/equipments/status/refresh", new { ids = new[] { equipment } });
        HttpResponseMessage sync = await client.PostAsync("/api/equipments/status/sync", null);
        HttpResponseMessage progress = await client.GetAsync("/api/equipments/status/sync");

        Assert.Equal(HttpStatusCode.NotFound, batch.StatusCode);
        Assert.Contains("equipment-status-unavailable", await batch.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, sync.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, progress.StatusCode);
        Assert.Contains("equipment-status-unavailable", await progress.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        JsonArray list = JsonNode.Parse(await client.GetStringAsync("/api/equipments"))!.AsArray();

        Assert.NotEmpty(list);
        Assert.All(list, row => Assert.Null(row!["status"]));
        Assert.Empty(JsonNode.Parse(await client.GetStringAsync("/api/equipments?status=normal"))!.AsArray());

        JsonObject counts = JsonNode.Parse(
            await client.GetStringAsync("/api/equipments/status/counts"))!.AsObject();

        Assert.Equal(5, counts.Count);
        Assert.All(counts, pair => Assert.Equal(0, (int)pair.Value!));
    }
}

public sealed class EquipmentStatusCountsContractTests : IClassFixture<PortalWithProjection>
{
    private static readonly DateTime Now = new(2026, 11, 10, 9, 0, 0, DateTimeKind.Utc);

    private readonly PortalWithProjection _portal;

    public EquipmentStatusCountsContractTests(PortalWithProjection portal)
    {
        _portal = portal;
    }

    [Fact]
    public async Task TheCountsComeFromTheProjectionInsideTheScopeOfTheSessionAndFollowTheSearch()
    {
        _portal.Store.ForgetStatuses(TestCompanies.EnergyCnpj);
        _portal.Store.ForgetStatuses(TestCompanies.DistributorCnpj);
        await _portal.Store.Store().SaveStatusesAsync(
            TestCompanies.EnergyCnpj,
            [
                Status(TestCompanies.EnergyCnpj, "TR-100", OverallStatus.NonConforming),
                Status(TestCompanies.EnergyCnpj, "TR-101", OverallStatus.NonConforming),
                Status(TestCompanies.EnergyCnpj, "TR-200", OverallStatus.Warning),
                Status(TestCompanies.EnergyCnpj, "RE-300", OverallStatus.Normal),
                Status(TestCompanies.EnergyCnpj, "RE-301", OverallStatus.Normal),
                Status(TestCompanies.EnergyCnpj, "RE-302", OverallStatus.Normal),
                Status(TestCompanies.EnergyCnpj, "RE-400", OverallStatus.NoReport)
            ],
            CancellationToken.None);
        await _portal.Store.Store().SaveStatusesAsync(
            TestCompanies.DistributorCnpj,
            [
                Status(TestCompanies.DistributorCnpj, "TR-900", OverallStatus.Warning),
                Status(TestCompanies.DistributorCnpj, "TR-901", OverallStatus.Unclassified)
            ],
            CancellationToken.None);

        using HttpClient energy = _portal.CreateClientOf(TestCompanies.EnergyCnpj);
        using HttpClient distributor = _portal.CreateClientOf(TestCompanies.DistributorCnpj);
        using HttpClient both = _portal.CreateClientOf(TestCompanies.EnergyCnpj, TestCompanies.DistributorCnpj);

        HttpResponseMessage response = await energy.GetAsync("/api/equipments/status/counts");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            """{"nao-conforme":2,"alerta":1,"normal":3,"sem-laudo":1,"sem-classificacao":0}""",
            await response.Content.ReadAsStringAsync());
        Assert.Equal(
            """{"nao-conforme":0,"alerta":1,"normal":0,"sem-laudo":0,"sem-classificacao":1}""",
            await distributor.GetStringAsync("/api/equipments/status/counts"));
        Assert.Equal(
            """{"nao-conforme":2,"alerta":2,"normal":3,"sem-laudo":1,"sem-classificacao":1}""",
            await both.GetStringAsync("/api/equipments/status/counts"));
        Assert.Equal(
            """{"nao-conforme":2,"alerta":1,"normal":0,"sem-laudo":0,"sem-classificacao":0}""",
            await energy.GetStringAsync("/api/equipments/status/counts?search=%20TR-%20"));
        Assert.Equal(
            """{"nao-conforme":0,"alerta":0,"normal":0,"sem-laudo":0,"sem-classificacao":0}""",
            await energy.GetStringAsync("/api/equipments/status/counts?search=TR-9"));

        HttpResponseMessage filtered = await energy.GetAsync("/api/equipments?status=normal&search=RE-&page=1&pageSize=10");
        JsonObject searched = JsonNode.Parse(
            await energy.GetStringAsync("/api/equipments/status/counts?search=RE-"))!.AsObject();

        Assert.Equal("3", string.Join(",", filtered.Headers.GetValues(PageQuery.TotalCountHeader)));
        Assert.Equal(3, (int)searched["normal"]!);
    }

    [Fact]
    public async Task TheSortKeyOfTheRowsPutsThemInTheOrderOfTheFilteredList()
    {
        using PortalWithProjection portal = new();
        using HttpClient client = portal.CreateClientOf(TestCompanies.EnergyCnpj);

        await portal.Store.Store().SaveStatusesAsync(
            TestCompanies.EnergyCnpj,
            [
                Ordered("B-2", new DateTime(2026, 9, 1, 8, 0, 0), new DateTime(2026, 8, 1)),
                Ordered("A-9", new DateTime(2026, 9, 1, 8, 0, 0), new DateTime(2026, 8, 1)),
                Ordered("C-1", new DateTime(2026, 9, 1, 8, 0, 0), new DateTime(2026, 8, 2)),
                Ordered("D-1", new DateTime(2026, 9, 1, 17, 30, 0), new DateTime(2026, 7, 1)),
                Ordered("E-1", new DateTime(2026, 3, 1), new DateTime(2026, 8, 5)),
                Ordered("F-1", null, new DateTime(2026, 8, 9))
            ],
            CancellationToken.None);

        JsonArray rows = JsonNode.Parse(
            await client.GetStringAsync("/api/equipments?status=alerta&page=1&pageSize=10"))!.AsArray();
        string[] keys = [.. rows.Select(row => (string)row!["status"]!["sortKey"]!)];

        Assert.Equal(
            ["D-1", "C-1", "A-9", "B-2", "E-1", "F-1"],
            rows.Select(row => (string?)row!["serialNumber"]));
        Assert.Equal(keys.Order(StringComparer.Ordinal), keys);
        Assert.Equal(6, keys.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task TheCountsNeedASessionAndASearchInsideTheLimit()
    {
        using HttpClient anonymous = _portal.CreateClientWithToken(null);
        using HttpClient client = _portal.CreateClientOf(TestCompanies.EnergyCnpj);

        HttpResponseMessage tooLong = await client.GetAsync(
            "/api/equipments/status/counts?search=" + new string('x', 101));

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await anonymous.GetAsync("/api/equipments/status/counts")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Contains("invalid-search", await tooLong.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenThePortalStoreDoesNotAnswerTheCountsSayThatTheStoreIsOut()
    {
        using PortalWithProjection broken = new();
        using HttpClient client = broken.CreateClientOf(TestCompanies.EnergyCnpj);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/equipments/status/counts")).StatusCode);

        using (Microsoft.Data.Sqlite.SqliteCommand drop = broken.Store.Connection.CreateCommand())
        {
            drop.CommandText = "DROP TABLE EquipmentStatuses";
            drop.ExecuteNonQuery();
        }

        HttpResponseMessage response = await client.GetAsync("/api/equipments/status/counts");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Contains(
            "equipment-status-store-unavailable",
            await response.Content.ReadAsStringAsync(),
            StringComparison.Ordinal);
    }

    private static EquipmentStatus Ordered(string key, DateTime? lastReport, DateTime mostRecent)
    {
        return new EquipmentStatus(
            TestCompanies.EnergyCnpj,
            new ProjectedEquipment(
                key, key, key, null, "TRANSFORMADOR", false, TestCompanies.Energy,
                "LACTEC-00001/2026", 1, mostRecent, ["LACTEC-00001/2026"]),
            lastReport,
            null,
            null,
            OverallStatus.Warning,
            Now);
    }

    private static EquipmentStatus Status(string cnpj, string key, OverallStatus overall)
    {
        return new EquipmentStatus(
            cnpj,
            new ProjectedEquipment(
                key, key, key, null, "TRANSFORMADOR", false, TestCompanies.Energy,
                "LACTEC-00001/2026", 1, new DateTime(2026, 8, 1), ["LACTEC-00001/2026"]),
            null,
            null,
            null,
            overall,
            Now);
    }
}
