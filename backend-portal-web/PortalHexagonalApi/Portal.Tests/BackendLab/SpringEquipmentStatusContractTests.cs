using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;

using Portal.Adapters.BackendLab;
using Portal.Api.LabResults;
using Portal.Application.LabResults;

using Xunit;

namespace Portal.Tests.BackendLab;

/// <summary>
/// Com o Spring a situacao do equipamento chega pronta na consulta, calculada das
/// classificacoes publicadas. Nao ha leitura de laudo nem fila: atualizar responde na hora,
/// sem nada pendente, e a tela relê a lista.
/// </summary>
public sealed class SpringEquipmentStatusContractTests
{
    private static readonly string EquipmentId = OpaqueIdentifier.Encode("eq-1");

    private const string Equipment = """
        {"id":"eq-1","company":{"id":"company-1","name":"Empresa"},
         "serialNumber":"S-1","tag":"TAG-1","type":"TRANSFORMADOR","substation":"Subestação A",
         "publishedAnalysisCount":2,
         "latestPublishedAnalysis":{"id":"9","reportId":"9","testId":"t-9","reportCode":"9",
           "publishedAt":"2026-11-23T18:43:12Z","pdfAvailable":true},
         "status":{"overall":"alerta",
           "chromatography":{"classification":"alerta","reportId":"9","publishedAt":"2026-11-23T18:43:12Z"},
           "physicalChemical":{"classification":null,"reportId":"8","publishedAt":"2026-11-20T15:00:00Z"},
           "lastPublishedAt":"2026-11-23T18:43:12Z"}}
        """;

    [Fact]
    public async Task TheListingCarriesTheStatusComputedBySpringAndTheFilterIsAppliedThere()
    {
        using Origin origin = new();
        using SpringPortal portal = new(origin);
        using HttpClient client = SignedIn(portal);

        using HttpResponseMessage response = await client.GetAsync("/api/equipments?page=1&pageSize=10&status=alerta");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonNode status = JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsArray().Single()!["status"]!;
        Assert.Equal("alerta", (string?)status["overall"]);
        Assert.Equal("alerta", (string?)status["chromatography"]!["conformity"]);
        Assert.Null((string?)status["physicalChemical"]!["conformity"]);
        Assert.Equal("2026-11-23", (string?)status["lastReportDate"]);
        Assert.False(string.IsNullOrEmpty((string?)status["sortKey"]));

        Uri request = Assert.Single(origin.Requests);
        Assert.Equal("/api/client/equipments", request.AbsolutePath);
        Assert.Equal("alerta", QueryHelpers.ParseQuery(request.Query)["status"].ToString());
    }

    [Fact]
    public async Task TheCountsComeFromSpringAndFollowTheSearch()
    {
        using Origin origin = new();
        using SpringPortal portal = new(origin);
        using HttpClient client = SignedIn(portal);

        using HttpResponseMessage response = await client.GetAsync("/api/equipments/status/counts?search=TR");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonObject counts = JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsObject();
        Assert.Equal(1, (int)counts["nao-conforme"]!);
        Assert.Equal(2, (int)counts["alerta"]!);
        Assert.Equal(3, (int)counts["normal"]!);
        Assert.Equal(4, (int)counts["sem-laudo"]!);
        Assert.Equal(0, (int)counts["sem-classificacao"]!);

        Uri request = Assert.Single(origin.Requests);
        Assert.Equal("/api/client/equipments/status-counts", request.AbsolutePath);
        Assert.Equal("TR", QueryHelpers.ParseQuery(request.Query)["search"].ToString());
        Assert.Equal("Bearer client-session", Assert.Single(origin.Authorizations));
    }

    [Fact]
    public async Task TheStatusOfOneEquipmentIsReadFromSpring()
    {
        using Origin origin = new();
        using SpringPortal portal = new(origin);
        using HttpClient client = SignedIn(portal);

        using HttpResponseMessage response = await client.GetAsync($"/api/equipments/{EquipmentId}/status");
        using HttpResponseMessage unknown = await client.GetAsync(
            $"/api/equipments/{OpaqueIdentifier.Encode("eq-404")}/status");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("alerta", (string?)JsonNode.Parse(await response.Content.ReadAsStringAsync())!["overall"]);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task RefreshingAnswersAtOnceWithNothingPendingAndNothingRunning()
    {
        using Origin origin = new();
        using SpringPortal portal = new(origin);
        using HttpClient client = SignedIn(portal);

        using HttpResponseMessage one = await client.PostAsync($"/api/equipments/{EquipmentId}/status/refresh", null);
        using HttpResponseMessage unknown = await client.PostAsync(
            $"/api/equipments/{OpaqueIdentifier.Encode("eq-404")}/status/refresh", null);
        using HttpResponseMessage visible = await client.PostAsJsonAsync(
            "/api/equipments/status/refresh", new { ids = new[] { EquipmentId } });
        using HttpResponseMessage all = await client.PostAsync("/api/equipments/status/sync", null);
        using HttpResponseMessage progress = await client.GetAsync("/api/equipments/status/sync");

        Assert.Equal(HttpStatusCode.Accepted, one.StatusCode);
        Assert.Empty(JsonNode.Parse(await one.Content.ReadAsStringAsync())!["pending"]!.AsArray());
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, visible.StatusCode);
        Assert.Empty(JsonNode.Parse(await visible.Content.ReadAsStringAsync())!["pending"]!.AsArray());
        Assert.Equal(HttpStatusCode.Accepted, all.StatusCode);
        Assert.False((bool)JsonNode.Parse(await all.Content.ReadAsStringAsync())!["running"]!);
        Assert.Equal(HttpStatusCode.OK, progress.StatusCode);
        Assert.False((bool)JsonNode.Parse(await progress.Content.ReadAsStringAsync())!["running"]!);
    }

    [Fact]
    public async Task WithoutTheClientSessionRefreshingAndTheChannelAskToSignInAgain()
    {
        using Origin origin = new();
        using SpringPortal portal = new(origin);
        using HttpClient client = portal.CreateClient();

        using HttpResponseMessage all = await client.PostAsync("/api/equipments/status/sync", null);
        using HttpResponseMessage events = await client.GetAsync("/api/events");

        Assert.Equal(HttpStatusCode.Unauthorized, all.StatusCode);
        Assert.Equal("Bearer", all.Headers.WwwAuthenticate.Single().Scheme);
        Assert.Equal(HttpStatusCode.Unauthorized, events.StatusCode);
        Assert.Empty(origin.Requests);
    }

    [Fact]
    public async Task TheEventsChannelOpensWithPingsOnlyInsteadOfRefusingTheSession()
    {
        using Origin origin = new();
        using SpringPortal portal = new(origin);
        using HttpClient client = SignedIn(portal);
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(20));

        using HttpResponseMessage response = await client.GetAsync(
            "/api/events", HttpCompletionOption.ResponseHeadersRead, limit.Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);

        using StreamReader reader = new(await response.Content.ReadAsStreamAsync(limit.Token));
        Assert.Equal("event: ping", await reader.ReadLineAsync(limit.Token));
        Assert.Empty(origin.Requests);
    }

    private static HttpClient SignedIn(SpringPortal portal)
    {
        HttpClient client = portal.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "client-session");
        return client;
    }

    private sealed class SpringPortal(Origin origin) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("Portal:DataSource", "backend-lab");
            builder.UseSetting("BackendLab:BaseUrl", "https://spring.test/");
            builder.UseSetting("LabResults:Source", "backend-lab");
            builder.UseSetting("EquipmentRegistry:Source", "backend-lab");
            builder.UseSetting("LaboratoryProgress:Source", "not-connected");
            builder.UseSetting("ReportDocuments:Source", "not-connected");
            builder.UseSetting("AutoLab:Server", "");
            builder.ConfigureTestServices(services =>
                services.AddHttpClient<IClientLabResultsRepository, BackendLabClientLabResultsRepository>()
                    .ConfigurePrimaryHttpMessageHandler(() => origin));
        }
    }

    private sealed class Origin : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];
        public List<string?> Authorizations { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            Authorizations.Add(request.Headers.Authorization?.ToString());

            string? body = request.RequestUri!.AbsolutePath switch
            {
                "/api/client/equipments" => $$"""{"items":[{{Equipment}}],"page":1,"pageSize":10,"totalItems":1}""",
                "/api/client/equipments/eq-1" => Equipment,
                "/api/client/equipments/status-counts" =>
                    """{"nao-conforme":1,"alerta":2,"normal":3,"sem-laudo":4,"sem-classificacao":0}""",
                _ => null
            };

            return Task.FromResult(body is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json")
                });
        }
    }
}
