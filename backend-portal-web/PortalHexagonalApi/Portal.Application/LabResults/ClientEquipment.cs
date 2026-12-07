using Portal.Application.ReportDocuments;
using Portal.Application.ReportProjection;

namespace Portal.Application.LabResults;

/// <summary>Cadastro e resumo das publicações visíveis para o cliente autenticado.</summary>
public sealed record ClientEquipment(
    string Id,
    string? SerialNumber,
    string? Tag,
    string? Type,
    string? Substation,
    decimal? PrimaryVoltageKv,
    string? Manufacturer,
    int? ManufactureYear,
    decimal? PowerMva,
    string? OilType,
    decimal? OilVolumeLiters,
    string CompanyId,
    string CompanyName,
    int PublishedAnalysisCount,
    ClientAnalysisSummary? LatestPublishedAnalysis,
    ClientEquipmentStatus? Status = null);

/// <summary>
/// Situação calculada pela fonte do cliente no momento da consulta, a partir das
/// classificações técnicas publicadas. Não passa por leitura de laudo nem por fila: está
/// sempre em dia com o que foi publicado.
/// </summary>
public sealed record ClientEquipmentStatus(
    OverallStatus Overall,
    ClientSectionStatus? Chromatography,
    ClientSectionStatus? PhysicalChemical,
    DateTimeOffset? LastPublishedAt);

/// <summary>A classificação da publicação mais recente de um tipo de análise.</summary>
public sealed record ClientSectionStatus(
    Conformity? Conformity,
    string ReportId,
    DateTimeOffset? PublishedAt);
