using System.Globalization;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;

using Microsoft.AspNetCore.Mvc;

using Portal.Api.Configuration;
using Portal.Api.LabResults;
using Portal.Api.RealTime;
using Portal.Application.Visibility;

namespace Portal.Api.Controllers;

[ApiController]
[Route("api/events")]
public sealed class RealTimeController : ControllerBase
{
    public const string PingEvent = "ping";

    private const string LastEventHeader = "Last-Event-ID";

    private readonly InMemoryRealTimeChannel _channel;
    private readonly RealTimeOptions _options;
    private readonly PortalOptions _portalOptions;

    public RealTimeController(InMemoryRealTimeChannel channel, RealTimeOptions options, PortalOptions portalOptions)
    {
        _channel = channel;
        _options = options;
        _portalOptions = portalOptions;
    }

    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Connect(CancellationToken cancellationToken)
    {
        if (_portalOptions.DataSource == PortalOptions.BackendLabSource)
            return await ConnectWithoutPublisherAsync(cancellationToken);

        string? userKey = RealTimeUser.KeyOf(User);

        if (userKey is null) return this.TenantNotIdentified();

        RealTimeSubscription? subscription = _channel.TryOpen(
            userKey, CompanyScopeResolution.Resolve(User) ?? CompanyScope.None, LastEventReceived());

        if (subscription is null) return this.TooManyRealTimeConnections();

        Response.Headers["X-Accel-Buffering"] = "no";

        try
        {
            await TypedResults
                .ServerSentEvents(EventsOf(subscription, cancellationToken))
                .ExecuteAsync(HttpContext);
        }
        finally
        {
            subscription.Dispose();
        }

        return new EmptyResult();
    }

    /// <summary>
    /// Com o Spring a sessao nao e identificada por esta API e nada publica no canal: a
    /// situacao dos equipamentos e calculada na consulta. A tela ainda abre a conexao quando a
    /// lista traz situacao, e responder 401 a ela encerraria a sessao do cliente. A conexao
    /// fica aberta so com o ping, ate a duracao maxima ou ate o cliente sair.
    /// </summary>
    private async Task<IActionResult> ConnectWithoutPublisherAsync(CancellationToken cancellationToken)
    {
        if (!SpringBearerCredential.IsValid(Request.Headers.Authorization.ToString()))
        {
            Response.Headers.WWWAuthenticate = "Bearer";
            return this.ReportAuthenticationRequired();
        }

        Response.Headers["X-Accel-Buffering"] = "no";

        await TypedResults
            .ServerSentEvents(PingsOnly(cancellationToken))
            .ExecuteAsync(HttpContext);

        return new EmptyResult();
    }

    private async IAsyncEnumerable<SseItem<string>> PingsOnly(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using CancellationTokenSource duration = new(TimeSpan.FromMinutes(_options.MaxDurationMinutes));
        using CancellationTokenSource closing = CancellationTokenSource
            .CreateLinkedTokenSource(cancellationToken, duration.Token);
        TimeSpan pingInterval = TimeSpan.FromSeconds(_options.PingIntervalSeconds);

        while (true)
        {
            yield return new SseItem<string>(string.Empty, PingEvent);

            try
            {
                await Task.Delay(pingInterval, closing.Token);
            }
            catch (OperationCanceledException)
            {
                yield break;
            }
        }
    }

    private async IAsyncEnumerable<SseItem<string>> EventsOf(
        RealTimeSubscription subscription,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using RealTimeSubscription open = subscription;
        using CancellationTokenSource duration = new(TimeSpan.FromMinutes(_options.MaxDurationMinutes));
        using CancellationTokenSource closing = CancellationTokenSource
            .CreateLinkedTokenSource(cancellationToken, duration.Token);

        yield return new SseItem<string>(string.Empty, PingEvent);

        if (open.Resume.MustReload) yield return ItemOf(RealTimeEvent.Reload);

        foreach (RealTimeEvent missed in open.Resume.Missed) yield return ItemOf(missed);

        TimeSpan pingInterval = TimeSpan.FromSeconds(_options.PingIntervalSeconds);

        while (true)
        {
            Wait waited = await WaitAsync(open, pingInterval, closing.Token);

            if (waited == Wait.Closed) yield break;

            if (waited == Wait.Quiet)
            {
                yield return new SseItem<string>(string.Empty, PingEvent);
                continue;
            }

            while (open.Events.TryRead(out RealTimeEvent? published)) yield return ItemOf(published);
        }
    }

    private static async Task<Wait> WaitAsync(
        RealTimeSubscription subscription,
        TimeSpan pingInterval,
        CancellationToken closing)
    {
        using CancellationTokenSource ping = CancellationTokenSource.CreateLinkedTokenSource(closing);
        ping.CancelAfter(pingInterval);

        try
        {
            return await subscription.Events.WaitToReadAsync(ping.Token) ? Wait.Event : Wait.Closed;
        }
        catch (OperationCanceledException)
        {
            return closing.IsCancellationRequested ? Wait.Closed : Wait.Quiet;
        }
    }

    private static SseItem<string> ItemOf(RealTimeEvent published)
    {
        return new SseItem<string>(published.DataJson, published.Name)
        {
            EventId = published.Id > 0 ? published.Id.ToString(CultureInfo.InvariantCulture) : null
        };
    }

    private long LastEventReceived()
    {
        return Request.Headers.TryGetValue(LastEventHeader, out var value)
            && long.TryParse(value.ToString(), out long number)
                ? number
                : 0;
    }

    private enum Wait
    {
        Event,
        Quiet,
        Closed
    }
}
