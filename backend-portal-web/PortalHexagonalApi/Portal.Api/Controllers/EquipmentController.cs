using Microsoft.AspNetCore.Mvc;

using Portal.Api.Authentication;
using Portal.Api.LabResults;
using Portal.Api.Nameplate;
using Portal.Api.ReportDocuments;
using Portal.Api.Configuration;
using Portal.Application.LabResults.Exceptions;
using Portal.Application.Nameplate.Exceptions;
using Portal.Application.LabResults;
using Portal.Application.LabResults.Ports.Inbound;
using Portal.Application.Paging;
using Portal.Application.ReportDocuments;
using Portal.Application.ReportDocuments.Exceptions;
using Portal.Application.ReportDocuments.Ports.Inbound;
using Portal.Application.ReportProjection;
using Portal.Application.ReportProjection.Exceptions;
using Portal.Application.ReportProjection.Ports.Inbound;
using Portal.Application.Reports.Exceptions;
using Portal.Application.Visibility;
using Portal.Domain.LabResults;
using Portal.Domain.Nameplate;

namespace Portal.Api.Controllers;

/// <summary>
/// A listagem de equipamentos e o detalhe de um deles, que as historias HU-05 e HU-06
/// pedem. Como no controller de indicadores, aqui nao mora regra nenhuma de laudo: resolve
/// endereco, resolve o escopo, chama a porta condutora e traduz para o corpo que a tela le.
/// </summary>
[ApiController]
[NoStore]
[Route("api/equipments")]
public sealed class EquipmentController : ControllerBase
{
    private readonly IForConsultingLabResults _labResults;
    private readonly IForConsultingClientLabResults _clientResults;
    private readonly IForDownloadingSignedReports _signedReports;
    private readonly IForArchivingEquipmentReports _archives;
    private readonly IForConsultingEquipmentStatus _statuses;
    private readonly LabResultsOptions _labResultsOptions;
    private readonly PortalOptions _portalOptions;
    private readonly TimeProvider _time;

    public EquipmentController(
        IForConsultingLabResults labResults,
        IForConsultingClientLabResults clientResults,
        IForDownloadingSignedReports signedReports,
        IForArchivingEquipmentReports archives,
        IForConsultingEquipmentStatus statuses,
        LabResultsOptions labResultsOptions,
        PortalOptions portalOptions,
        TimeProvider time)
    {
        _time = time;
        _labResults = labResults;
        _clientResults = clientResults;
        _signedReports = signedReports;
        _archives = archives;
        _statuses = statuses;
        _labResultsOptions = labResultsOptions;
        _portalOptions = portalOptions;
    }

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<EquipmentResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public Task<IActionResult> List(
        [FromQuery] PageQuery paging,
        [FromQuery(Name = "search")] string? searchText,
        [FromQuery(Name = "status")] string? statusText,
        CancellationToken cancellationToken)
    {
        if (!paging.TryToRequest(out PageRequest request))
            return Task.FromResult(this.InvalidPage());

        if (!EquipmentSearch.TryCreate(searchText, out EquipmentSearch? search))
            return Task.FromResult(this.InvalidEquipmentSearch());

        OverallStatus? wanted = null;

        if (statusText is not null)
        {
            if (!OverallStatusText.TryParse(statusText, out OverallStatus status))
                return Task.FromResult(this.InvalidEquipmentStatus());

            wanted = status;
        }

        // A fonte do cliente calcula a situacao na propria consulta e filtra antes de paginar,
        // entao nao ha projecao local a consultar nem fila de leitura de laudos.
        if (UsesClientBackend)
            return AnswerClientAsync(async () =>
            {
                Page<ClientEquipment> page = await _clientResults
                    .ListEquipmentAsync(search, wanted, request, cancellationToken);
                PageQuery.WriteHeaders(Response, page);
                DateTime consultedAt = _time.GetUtcNow().UtcDateTime;
                return Ok(page.Items.Select(equipment => ClientEquipmentResponseMapper.Listing(equipment, consultedAt)));
            });

        if (wanted is OverallStatus chosen)
        {
            return AnswerAsync(async scope =>
            {
                try
                {
                    Page<EquipmentStatus> statusPage = await _statuses
                        .ListAsync(scope, chosen, search, request, cancellationToken);

                    PageQuery.WriteHeaders(Response, statusPage);

                    return Ok(statusPage.Items.Select(EquipmentResponse.FromStatus));
                }
                catch (ReportProjectionUnavailableException)
                {
                    return this.EquipmentStatusStoreUnavailable();
                }
            });
        }

        return AnswerAsync(async scope =>
        {
            Page<EquipmentWithNameplate> equipmentPage = await _labResults
                .ListEquipmentAsync(scope, search, request, cancellationToken);

            PageQuery.WriteHeaders(Response, equipmentPage);

            IReadOnlyDictionary<string, EquipmentStatus> statuses = await _statuses.OfEquipmentAsync(
                scope,
                [.. equipmentPage.Items.Select(found => found.Equipment.EquipmentKey)],
                cancellationToken);

            return Ok(equipmentPage.Items.Select(found => BuildListingRow(found) with
            {
                Status = statuses.TryGetValue(found.Equipment.EquipmentKey, out EquipmentStatus? status)
                    ? EquipmentStatusResponse.From(status)
                    : null
            }));
        });
    }

    [HttpGet("status/counts")]
    [ProducesResponseType(typeof(EquipmentStatusCountsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public Task<IActionResult> CountByStatus(
        [FromQuery(Name = "search")] string? searchText,
        CancellationToken cancellationToken)
    {
        if (!EquipmentSearch.TryCreate(searchText, out EquipmentSearch? search))
            return Task.FromResult(this.InvalidEquipmentSearch());

        if (UsesClientBackend)
            return AnswerClientAsync(async () => Ok(EquipmentStatusCountsResponse.From(
                await _clientResults.CountEquipmentByStatusAsync(search, cancellationToken))));

        return AnswerAsync(async scope =>
        {
            try
            {
                return Ok(EquipmentStatusCountsResponse.From(
                    await _statuses.CountAsync(scope, search, cancellationToken)));
            }
            catch (ReportProjectionUnavailableException)
            {
                return this.EquipmentStatusStoreUnavailable();
            }
        });
    }

    [HttpGet("{id}")]
    [ProducesResponseType(typeof(EquipmentDetailResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<IActionResult> Get(string id, CancellationToken cancellationToken)
    {
        if (UsesClientBackend)
            return AnswerClientAsync(async () =>
            {
                if (!OpaqueIdentifier.TryDecode(id, out string equipmentId))
                    return this.UnreadableEquipmentIdentifier();

                ClientEquipment? equipment = await _clientResults
                    .GetEquipmentAsync(equipmentId, cancellationToken);
                return equipment is null
                    ? this.EquipmentWithoutAnalysis()
                    : Ok(ClientEquipmentResponseMapper.Detail(equipment));
            });

        return AnswerAboutOneAsync(id, cancellationToken, found =>
        {
            TestedEquipment equipment = found.Equipment;
            EquipmentNameplate? nameplate = found.Nameplate;

            return Ok(new EquipmentDetailResponse
            {
                Id = OpaqueIdentifier.Encode(equipment.EquipmentKey),
                SerialNumber = equipment.SerialNumber,
                Tag = equipment.DisplayLabel,
                EquipmentTag = nameplate?.Tag,
                Type = nameplate?.EquipmentType,
                Company = equipment.Company,
                Identification = equipment.MostRecentReport.Identification,
                ReportCount = found.ReportCount,
                MostRecentReportDate = WireDate.From(equipment.MostRecentReport.AnalysisEndDate),
                OilType = nameplate?.OilType,
                Voltage = nameplate?.Voltage,
                Power = NameplateWireText.PowerOf(nameplate),
                Manufacturer = nameplate?.Manufacturer,
                ManufacturingYear = nameplate?.ManufacturingYear,
                OilVolume = nameplate?.OilVolume,
                NameplateKnown = nameplate is not null
            });
        });
    }

    [HttpGet("{id}/reports")]
    [ProducesResponseType(typeof(IReadOnlyList<EquipmentReportResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<IActionResult> ListReports(
        string id,
        [FromQuery] PageQuery paging,
        CancellationToken cancellationToken)
    {
        if (!paging.TryToRequest(out PageRequest request))
            return Task.FromResult(this.InvalidPage());

        if (UsesClientBackend)
            return AnswerClientAsync(async () =>
            {
                if (!OpaqueIdentifier.TryDecode(id, out string equipmentId))
                    return this.UnreadableEquipmentIdentifier();

                Page<ClientAnalysis>? page = await _clientResults
                    .ListAnalysesOfEquipmentAsync(equipmentId, request, cancellationToken);
                if (page is null) return this.EquipmentWithoutAnalysis();

                PageQuery.WriteHeaders(Response, page);
                return Ok(page.Items.Select(MapClientReport));
            });

        return AnswerAsync(async scope =>
        {
            if (!OpaqueIdentifier.TryDecode(id, out string equipmentKey))
                return this.UnreadableEquipmentIdentifier();

            Page<EquipmentReportEntry>? reports;

            try
            {
                reports = await _labResults
                    .ListReportsAsync(scope, equipmentKey, request, cancellationToken);
            }
            catch (ReportDocumentSourceUnavailableException)
            {
                return this.ReportDocumentSourceUnavailable();
            }

            if (reports is null) return this.EquipmentWithoutAnalysis();

            PageQuery.WriteHeaders(Response, reports);

            return Ok(reports.Items.Select(entry => new EquipmentReportResponse
            {
                Id = OpaqueIdentifier.Encode(entry.Report.ProtocoloLactec),
                Date = WireDate.From(entry.Report.AnalysisEndDate),
                AnalysisType = entry.Report.AnalysisType,
                Status = entry.Report.Status,
                HasSignedDocument = entry.HasSignedDocument,
                PdfAvailable = entry.HasSignedDocument
            }));
        });
    }

    [HttpGet("{id}/reports/{reportId}/document")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, "application/pdf")]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public Task<IActionResult> GetSignedReport(
        string id,
        string reportId,
        CancellationToken cancellationToken)
    {
        if (UsesClientBackend)
            return AnswerClientAsync(async () =>
            {
                if (!OpaqueIdentifier.TryDecode(id, out string equipmentId))
                    return this.UnreadableEquipmentIdentifier();

                if (!OpaqueIdentifier.TryDecode(reportId, out string publishedReportId))
                    return this.UnreadableReportIdentifier();

                Stream? content = await _clientResults.GetReportFileAsync(
                    equipmentId, publishedReportId, cancellationToken);
                if (content is null) return this.ReportDocumentNotFound();

                Response.Headers.CacheControl = "no-store";
                return File(content, "application/pdf", "relatorio.pdf", enableRangeProcessing: true);
            });

        return AnswerAsync(async scope =>
        {
            if (!OpaqueIdentifier.TryDecode(id, out string equipmentKey))
                return this.UnreadableEquipmentIdentifier();

            if (!OpaqueIdentifier.TryDecode(reportId, out string protocoloLactec))
                return this.UnreadableReportIdentifier();

            SignedReportDocument? document;

            try
            {
                document = await _signedReports.GetSignedReportAsync(
                    scope, equipmentKey, protocoloLactec, cancellationToken);
            }
            catch (ReportDocumentSourceUnavailableException)
            {
                return this.ReportDocumentSourceUnavailable();
            }

            return document is null
                ? this.ReportDocumentNotFound()
                : File(document.Content, "application/pdf", SignedDocumentName.Of(document));
        });
    }

    [HttpGet("{id}/reports/archive")]
    [ProducesResponseType(typeof(FileStreamResult), StatusCodes.Status200OK, "application/zip")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public Task<IActionResult> GetReportArchive(string id, CancellationToken cancellationToken)
    {
        if (UsesClientBackend)
            return AnswerClientAsync(async () =>
            {
                if (!OpaqueIdentifier.TryDecode(id, out string equipmentId))
                    return this.UnreadableEquipmentIdentifier();

                return await ArchiveResponseAsync(
                    () => _clientResults.OpenReportArchiveAsync(equipmentId, cancellationToken),
                    cancellationToken);
            });

        return AnswerAsync(async scope =>
        {
            if (!OpaqueIdentifier.TryDecode(id, out string equipmentKey))
                return this.UnreadableEquipmentIdentifier();

            try
            {
                return await ArchiveResponseAsync(
                    () => _archives.OpenArchiveAsync(scope, equipmentKey, cancellationToken),
                    cancellationToken);
            }
            catch (ReportDocumentSourceUnavailableException)
            {
                return this.ReportDocumentSourceUnavailable();
            }
        });
    }

    private async Task<IActionResult> ArchiveResponseAsync(
        Func<Task<EquipmentReportArchive?>> open,
        CancellationToken cancellationToken)
    {
        EquipmentReportArchive? archive;

        try
        {
            archive = await open();
        }
        catch (ReportArchiveTooLargeException tooLarge)
        {
            return this.ReportArchiveTooLarge(tooLarge.ReportCount, tooLarge.MaxReports);
        }

        if (archive is null) return this.EquipmentWithoutAnalysis();

        IAsyncEnumerator<ArchivedReportFile> files = archive
            .ReadFilesAsync(cancellationToken)
            .GetAsyncEnumerator(cancellationToken);

        try
        {
            if (await files.MoveNextAsync())
                return new ReportArchiveResult(archive.FileName, files);
        }
        catch
        {
            await files.DisposeAsync();
            throw;
        }

        await files.DisposeAsync();
        return NoContent();
    }

    /// <summary>
    /// O preambulo de toda rota desta classe: resolve o escopo e traduz a falha da fonte.
    /// Estava copiado em cada metodo, e copia de tratamento de erro diverge em silencio,
    /// porque basta uma das copias ganhar um caso novo.
    /// </summary>
    private async Task<IActionResult> AnswerAsync(Func<CompanyScope, Task<IActionResult>> answer)
    {
        if (_labResultsOptions.Source == LabResultsOptions.NotConnectedSource)
            return this.LabIntegrationPending();

        CompanyScope? scope = CompanyScopeResolution.Resolve(User);

        if (scope is null) return this.TenantNotIdentified();

        try
        {
            return await answer(scope);
        }
        catch (Exception failure) when (IsSourceFailure(failure))
        {
            return this.LabTestSourceUnavailable();
        }
    }

    private bool UsesClientBackend =>
        _portalOptions.DataSource == PortalOptions.BackendLabSource
        && _labResultsOptions.Source == LabResultsOptions.BackendLabSource;

    private async Task<IActionResult> AnswerClientAsync(Func<Task<IActionResult>> answer)
    {
        try { return await answer(); }
        catch (ClientLabAuthenticationRequiredException) { return AuthenticationRequired(); }
        catch (ClientLabAccessForbiddenException) { return this.ReportAccessForbidden(); }
        catch (ClientLabRequestRejectedException) { return this.ClientLabRequestRejected(); }
        catch (ClientLabSourceUnavailableException) { return this.LabTestSourceUnavailable(); }
        catch (ReportAuthenticationRequiredException) { return AuthenticationRequired(); }
        catch (ReportAccessForbiddenException) { return this.ReportAccessForbidden(); }
        catch (ReportSourceUnavailableException) { return this.ReportSourceUnavailable(); }
    }

    private IActionResult AuthenticationRequired()
    {
        Response.Headers.WWWAuthenticate = "Bearer";
        return this.ReportAuthenticationRequired();
    }

    private static EquipmentReportResponse MapClientReport(ClientAnalysis analysis)
    {
        ReportAnalysisType type = analysis.AnalysisType switch
        {
            "physical-chemical" => ReportAnalysisType.PhysicalChemical,
            "chromatography" => ReportAnalysisType.Chromatography,
            _ => ReportAnalysisType.Other
        };

        // A linha documental representa a publicação liberada. A data continua sendo
        // publicadaEm, não a conclusão efetiva do ensaio nem uma etapa comercial.
        return new EquipmentReportResponse
        {
            Id = OpaqueIdentifier.Encode(analysis.ReportId),
            Date = ClientEquipmentResponseMapper.AnalysisDate(analysis),
            AnalysisType = type,
            AnalysisTypeCode = analysis.AnalysisType,
            Status = ReportStatus.Completed,
            HasSignedDocument = false,
            PdfAvailable = analysis.PdfAvailable
        };
    }

    /// <summary>
    /// As duas rotas que falam de um equipamento so fazem a mesma travessia: decodificar o
    /// identificador opaco, achar o equipamento e responder 404 quando nao ha nenhum. O que
    /// muda entre elas e apenas o corpo da resposta.
    /// </summary>
    private Task<IActionResult> AnswerAboutOneAsync(
        string id,
        CancellationToken cancellationToken,
        Func<EquipmentWithNameplate, IActionResult> describe)
    {
        return AnswerAsync(async scope =>
        {
            if (!OpaqueIdentifier.TryDecode(id, out string equipmentKey))
                return this.UnreadableEquipmentIdentifier();

            EquipmentWithNameplate? found = await _labResults
                .GetEquipmentAsync(scope, equipmentKey, cancellationToken);

            return found is null ? this.EquipmentWithoutAnalysis() : describe(found);
        });
    }

    private static EquipmentResponse BuildListingRow(EquipmentWithNameplate found)
    {
        TestedEquipment equipment = found.Equipment;

        return new EquipmentResponse
        {
            Id = OpaqueIdentifier.Encode(equipment.EquipmentKey),
            SerialNumber = equipment.SerialNumber,
            Tag = equipment.DisplayLabel,
            EquipmentTag = found.Nameplate?.Tag,
            Type = found.Nameplate?.EquipmentType,
            Company = equipment.Company,
            Identification = equipment.MostRecentReport.Identification,
            ReportCount = found.ReportCount,
            MostRecentReportDate = WireDate.From(equipment.MostRecentReport.AnalysisEndDate),
            NameplateKnown = found.Nameplate is not null
        };
    }

    /// <summary>
    /// A queda do cadastro entra aqui junto com a queda da fonte de ensaios, e as duas
    /// respondem 502. E escolha discutivel de proposito, e esta declarada: a placa e
    /// acessoria e a listagem poderia ser servida sem ela, mas servir a listagem com tipo,
    /// tensao e potencia em branco enquanto o cadastro esta fora do ar diria ao cliente que
    /// ninguem sabe esses dados, que e falso, e ele nao teria como notar a diferenca.
    /// Enquanto o corpo nao tiver um campo que diga "o cadastro nao respondeu", recusar a
    /// resposta inteira e o que nao mente.
    /// </summary>
    private static bool IsSourceFailure(Exception exception)
    {
        return exception is LabTestSourceUnavailableException
            or NameplateSourceUnavailableException;
    }
}
