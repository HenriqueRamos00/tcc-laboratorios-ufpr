using Microsoft.AspNetCore.Mvc;

using Portal.Api.Authentication;
using Portal.Api.Configuration;
using Portal.Api.LabResults;
using Portal.Api.RealTime;
using Portal.Application.LabResults;
using Portal.Application.LabResults.Exceptions;
using Portal.Application.LabResults.Ports.Inbound;
using Portal.Application.Nameplate.Exceptions;
using Portal.Application.ReportProjection;
using Portal.Application.ReportProjection.Exceptions;
using Portal.Application.ReportProjection.Ports.Inbound;
using Portal.Application.Visibility;

namespace Portal.Api.Controllers;

/// <summary>
/// A situacao dos equipamentos e o pedido para atualiza-la. Com os laudos do AutoLAB a
/// situacao vem da projecao local, preenchida por uma fila que le os PDFs assinados. Com a
/// fonte do cliente a situacao e calculada na propria consulta: nao ha fila, e atualizar
/// so pede a tela para consultar de novo.
/// </summary>
[ApiController]
[NoStore]
[Route("api/equipments")]
public sealed class EquipmentStatusController : ControllerBase
{
    private readonly IForConsultingLabResults _labResults;
    private readonly IForConsultingClientLabResults _clientResults;
    private readonly IForConsultingEquipmentStatus _statuses;
    private readonly IReportLoad _load;
    private readonly LabResultsOptions _labResultsOptions;
    private readonly PortalOptions _portalOptions;
    private readonly ReportLoadOptions _loadOptions;
    private readonly TimeProvider _time;

    public EquipmentStatusController(
        IForConsultingLabResults labResults,
        IForConsultingClientLabResults clientResults,
        IForConsultingEquipmentStatus statuses,
        IReportLoad load,
        LabResultsOptions labResultsOptions,
        PortalOptions portalOptions,
        ReportLoadOptions loadOptions,
        TimeProvider time)
    {
        _clientResults = clientResults;
        _time = time;
        _loadOptions = loadOptions;
        _labResults = labResults;
        _statuses = statuses;
        _load = load;
        _labResultsOptions = labResultsOptions;
        _portalOptions = portalOptions;
    }

    [HttpGet("{id}/status")]
    [ProducesResponseType(typeof(EquipmentStatusResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(string id, CancellationToken cancellationToken)
    {
        if (UsesClientBackend)
            return await AnswerClientAsync(async () =>
            {
                if (!OpaqueIdentifier.TryDecode(id, out string equipmentId))
                    return this.UnreadableEquipmentIdentifier();

                ClientEquipment? equipment = await _clientResults.GetEquipmentAsync(equipmentId, cancellationToken);

                if (equipment is null) return this.EquipmentWithoutAnalysis();

                EquipmentStatusResponse? status = ClientEquipmentResponseMapper.Status(
                    equipment, _time.GetUtcNow().UtcDateTime);

                return status is null ? NoContent() : Ok(status);
            });

        if (!IsAvailable) return this.EquipmentStatusUnavailable();

        if (!OpaqueIdentifier.TryDecode(id, out string equipmentKey))
            return this.UnreadableEquipmentIdentifier();

        CompanyScope? scope = CompanyScopeResolution.Resolve(User);

        if (scope is null) return this.TenantNotIdentified();

        EquipmentStatus? status = await StatusOfAsync(scope, equipmentKey, cancellationToken);

        return status is null ? NoContent() : Ok(EquipmentStatusResponse.From(status));
    }

    [HttpPost("{id}/status/refresh")]
    [ProducesResponseType(typeof(EquipmentStatusAcceptedResponse), StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Refresh(string id, CancellationToken cancellationToken)
    {
        if (UsesClientBackend)
            return await AnswerClientAsync(async () =>
            {
                if (!OpaqueIdentifier.TryDecode(id, out string equipmentId))
                    return this.UnreadableEquipmentIdentifier();

                return await _clientResults.GetEquipmentAsync(equipmentId, cancellationToken) is null
                    ? this.EquipmentWithoutAnalysis()
                    : AlreadyCurrent();
            });

        if (!IsAvailable) return this.EquipmentStatusUnavailable();

        if (!OpaqueIdentifier.TryDecode(id, out string equipmentKey))
            return this.UnreadableEquipmentIdentifier();

        CompanyScope? scope = CompanyScopeResolution.Resolve(User);
        string? userKey = RealTimeUser.KeyOf(User);

        if (scope is null || userKey is null) return this.TenantNotIdentified();

        try
        {
            if (await _labResults.GetEquipmentAsync(scope, equipmentKey, cancellationToken) is null)
                return this.EquipmentWithoutAnalysis();
        }
        catch (Exception failure) when (failure is LabTestSourceUnavailableException
            or NameplateSourceUnavailableException)
        {
            return this.LabTestSourceUnavailable();
        }

        try
        {
            return AcceptedOf(_load.RequestEquipment(scope, equipmentKey, userKey));
        }
        catch (EquipmentRefreshQueueFullException)
        {
            return this.EquipmentRefreshQueueFull();
        }
    }

    [HttpPost("status/refresh")]
    [ProducesResponseType(typeof(EquipmentStatusAcceptedResponse), StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> RefreshVisible(
        [FromBody] EquipmentStatusBatchRequest request,
        CancellationToken cancellationToken)
    {
        if (!IsAvailable && !UsesClientBackend) return this.EquipmentStatusUnavailable();

        if (request.Ids is not { Count: > 0 } ids || ids.Count > _loadOptions.MaxEquipmentPerBatch)
            return this.TooManyEquipment(_loadOptions.MaxEquipmentPerBatch);

        List<string> equipmentKeys = [];

        foreach (string id in ids)
        {
            if (!OpaqueIdentifier.TryDecode(id, out string equipmentKey))
                return this.UnreadableEquipmentIdentifier();

            equipmentKeys.Add(equipmentKey);
        }

        if (UsesClientBackend) return WithClientSession(AlreadyCurrent);

        CompanyScope? scope = CompanyScopeResolution.Resolve(User);
        string? userKey = RealTimeUser.KeyOf(User);

        if (scope is null || userKey is null) return this.TenantNotIdentified();

        try
        {
            return AcceptedOf(await _load.RequestVisibleAsync(scope, equipmentKeys, userKey, cancellationToken));
        }
        catch (EquipmentRefreshQueueFullException)
        {
            return this.EquipmentRefreshQueueFull();
        }
    }

    [HttpPost("status/sync")]
    [ProducesResponseType(typeof(EquipmentSyncResponse), StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> RefreshAll(CancellationToken cancellationToken)
    {
        if (UsesClientBackend)
            return WithClientSession(() => StatusCode(
                StatusCodes.Status202Accepted, EquipmentSyncResponse.From(RefreshProgress.Idle)));

        if (!IsAvailable) return this.EquipmentStatusUnavailable();

        CompanyScope? scope = CompanyScopeResolution.Resolve(User);
        string? userKey = RealTimeUser.KeyOf(User);

        if (scope is null || userKey is null) return this.TenantNotIdentified();

        try
        {
            return StatusCode(
                StatusCodes.Status202Accepted,
                EquipmentSyncResponse.From(await _load.RequestAllAsync(scope, userKey, cancellationToken)));
        }
        catch (LabTestSourceUnavailableException)
        {
            return this.LabTestSourceUnavailable();
        }
        catch (EquipmentRefreshQueueFullException)
        {
            return this.EquipmentRefreshQueueFull();
        }
    }

    [HttpGet("status/sync")]
    [ProducesResponseType(typeof(EquipmentSyncResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public IActionResult Progress()
    {
        if (UsesClientBackend)
            return WithClientSession(() => Ok(EquipmentSyncResponse.From(RefreshProgress.Idle)));

        if (!IsAvailable) return this.EquipmentStatusUnavailable();

        string? userKey = RealTimeUser.KeyOf(User);

        if (CompanyScopeResolution.Resolve(User) is null || userKey is null) return this.TenantNotIdentified();

        return Ok(EquipmentSyncResponse.From(_load.ProgressOf(userKey)));
    }

    private IActionResult AcceptedOf(IReadOnlyList<string> equipmentKeys)
    {
        return StatusCode(StatusCodes.Status202Accepted, EquipmentStatusAcceptedResponse.From(equipmentKeys));
    }

    private bool UsesClientBackend =>
        _portalOptions.DataSource == PortalOptions.BackendLabSource
        && _labResultsOptions.Source == LabResultsOptions.BackendLabSource;

    /// <summary>
    /// A situacao da fonte do cliente nunca fica para depois: nada entra em fila e nenhum
    /// equipamento fica pendente, entao a tela recarrega a lista e ja recebe a situacao atual.
    /// </summary>
    private IActionResult AlreadyCurrent()
    {
        return AcceptedOf([]);
    }

    /// <summary>
    /// Atualizar nao le a fonte, mas continua sendo pedido de uma sessao de cliente. Sem o
    /// Bearer, a resposta e a mesma das consultas que seguem para a fonte.
    /// </summary>
    private IActionResult WithClientSession(Func<IActionResult> answer)
    {
        if (SpringBearerCredential.IsValid(Request.Headers.Authorization.ToString())) return answer();

        Response.Headers.WWWAuthenticate = "Bearer";
        return this.ReportAuthenticationRequired();
    }

    private async Task<IActionResult> AnswerClientAsync(Func<Task<IActionResult>> answer)
    {
        try
        {
            return await answer();
        }
        catch (ClientLabAuthenticationRequiredException)
        {
            Response.Headers.WWWAuthenticate = "Bearer";
            return this.ReportAuthenticationRequired();
        }
        catch (ClientLabAccessForbiddenException)
        {
            return this.ReportAccessForbidden();
        }
        catch (ClientLabRequestRejectedException)
        {
            return this.ClientLabRequestRejected();
        }
        catch (ClientLabSourceUnavailableException)
        {
            return this.LabTestSourceUnavailable();
        }
    }

    private bool IsAvailable =>
        _load.IsAvailable
        && _labResultsOptions.Source == LabResultsOptions.SqlServerSource
        && _portalOptions.DataSource != PortalOptions.BackendLabSource;

    private async Task<EquipmentStatus?> StatusOfAsync(
        CompanyScope scope,
        string equipmentKey,
        CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<string, EquipmentStatus> found = await _statuses
            .OfEquipmentAsync(scope, [equipmentKey.Trim()], cancellationToken);

        return found.GetValueOrDefault(equipmentKey.Trim());
    }
}
