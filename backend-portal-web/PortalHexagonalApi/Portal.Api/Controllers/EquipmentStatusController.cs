using Microsoft.AspNetCore.Mvc;

using Portal.Api.Authentication;
using Portal.Api.Configuration;
using Portal.Api.LabResults;
using Portal.Api.RealTime;
using Portal.Application.LabResults;
using Portal.Application.LabResults.Exceptions;
using Portal.Application.Nameplate.Exceptions;
using Portal.Application.ReportProjection;
using Portal.Application.ReportProjection.Exceptions;
using Portal.Application.Visibility;

namespace Portal.Api.Controllers;

[ApiController]
[NoStore]
[Route("api/equipments")]
public sealed class EquipmentStatusController : ControllerBase
{
    private readonly IForConsultingLabResults _labResults;
    private readonly IForConsultingEquipmentStatus _statuses;
    private readonly IReportLoad _load;
    private readonly LabResultsOptions _labResultsOptions;
    private readonly PortalOptions _portalOptions;
    private readonly ReportLoadOptions _loadOptions;

    public EquipmentStatusController(
        IForConsultingLabResults labResults,
        IForConsultingEquipmentStatus statuses,
        IReportLoad load,
        LabResultsOptions labResultsOptions,
        PortalOptions portalOptions,
        ReportLoadOptions loadOptions)
    {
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
        if (!IsAvailable) return this.EquipmentStatusUnavailable();

        if (request.Ids is not { Count: > 0 } ids || ids.Count > _loadOptions.MaxEquipmentPerBatch)
            return this.TooManyEquipment(_loadOptions.MaxEquipmentPerBatch);

        List<string> equipmentKeys = [];

        foreach (string id in ids)
        {
            if (!OpaqueIdentifier.TryDecode(id, out string equipmentKey))
                return this.UnreadableEquipmentIdentifier();

            equipmentKeys.Add(equipmentKey);
        }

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
        if (!IsAvailable) return this.EquipmentStatusUnavailable();

        string? userKey = RealTimeUser.KeyOf(User);

        if (CompanyScopeResolution.Resolve(User) is null || userKey is null) return this.TenantNotIdentified();

        return Ok(EquipmentSyncResponse.From(_load.ProgressOf(userKey)));
    }

    private IActionResult AcceptedOf(IReadOnlyList<string> equipmentKeys)
    {
        return StatusCode(StatusCodes.Status202Accepted, EquipmentStatusAcceptedResponse.From(equipmentKeys));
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
