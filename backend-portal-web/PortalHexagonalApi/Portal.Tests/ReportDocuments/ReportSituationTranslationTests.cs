using Portal.Adapters.ReportDocuments;
using Portal.Api.Reports;
using Portal.Domain.Reports;

using Xunit;

namespace Portal.Tests.ReportDocuments;

public sealed class ReportSituationTranslationTests
{
    [Theory]
    [InlineData("Em revisão", ReportSituation.UnderReview)]
    [InlineData("Emitido", ReportSituation.Issued)]
    [InlineData("Publicado", ReportSituation.Published)]
    [InlineData("Substituído", ReportSituation.Superseded)]
    [InlineData("  PUBLICADO ", ReportSituation.Published)]
    [InlineData("Cancelado", ReportSituation.Unrecognized)]
    public void TheAutoLabTextBecomesAPortalSituation(string written, ReportSituation expected)
    {
        Assert.Equal(expected, AutoLabReportSituation.Of(written));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ASituationTheSourceDidNotWriteStaysUnstated(string? written)
    {
        Assert.Null(AutoLabReportSituation.Of(written));
    }

    [Theory]
    [InlineData(ReportSituation.UnderReview, "Em revisão")]
    [InlineData(ReportSituation.Issued, "Emitido")]
    [InlineData(ReportSituation.Published, "Publicado")]
    [InlineData(ReportSituation.Superseded, "Substituído")]
    [InlineData(ReportSituation.Unrecognized, "Situação não reconhecida")]
    public void TheApiWritesEachSituationWithTheLabelTheScreenAlreadyShows(ReportSituation situation, string label)
    {
        Assert.Equal(label, ReportSituationText.Of(situation));
    }

    [Fact]
    public void EverySituationOfThePortalHasItsOwnLabel()
    {
        string?[] labels = [.. Enum.GetValues<ReportSituation>().Select(situation => ReportSituationText.Of(situation))];

        Assert.Equal(labels.Length, labels.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void ASituationOutsideTheKnownValuesIsShownAsUnrecognized()
    {
        Assert.Equal("Situação não reconhecida", ReportSituationText.Of((ReportSituation)999));
    }

    [Fact]
    public void ASituationTheSourceDidNotWriteHasNoLabel()
    {
        Assert.Null(ReportSituationText.Of(null));
    }

    [Fact]
    public void TheDefaultSituationIsTheUnrecognizedOne()
    {
        Assert.Equal(ReportSituation.Unrecognized, default(ReportSituation));
    }
}
