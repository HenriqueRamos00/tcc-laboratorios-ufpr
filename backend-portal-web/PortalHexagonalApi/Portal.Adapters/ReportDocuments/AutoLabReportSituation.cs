using Portal.Domain.Reports;

namespace Portal.Adapters.ReportDocuments;

public static class AutoLabReportSituation
{
    private static readonly Dictionary<string, ReportSituation> Written = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Em revisão"] = ReportSituation.UnderReview,
        ["Emitido"] = ReportSituation.Issued,
        ["Publicado"] = ReportSituation.Published,
        ["Substituído"] = ReportSituation.Superseded
    };

    public static ReportSituation? Of(string? situacaoRelatorio)
    {
        if (string.IsNullOrWhiteSpace(situacaoRelatorio)) return null;

        return Written.GetValueOrDefault(situacaoRelatorio.Trim(), ReportSituation.Unrecognized);
    }
}
