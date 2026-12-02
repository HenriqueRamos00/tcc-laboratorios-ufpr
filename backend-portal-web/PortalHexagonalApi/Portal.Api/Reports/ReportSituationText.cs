using Portal.Domain.Reports;

namespace Portal.Api.Reports;

public static class ReportSituationText
{
    private const string UnrecognizedLabel = "Situação não reconhecida";

    private static readonly Dictionary<ReportSituation, string> Labels = new()
    {
        [ReportSituation.Unrecognized] = UnrecognizedLabel,
        [ReportSituation.UnderReview] = "Em revisão",
        [ReportSituation.Issued] = "Emitido",
        [ReportSituation.Published] = "Publicado",
        [ReportSituation.Superseded] = "Substituído"
    };

    public static string? Of(ReportSituation? situation) =>
        situation is { } stated ? Labels.GetValueOrDefault(stated, UnrecognizedLabel) : null;
}
