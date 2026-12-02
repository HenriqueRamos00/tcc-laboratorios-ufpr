using System.Reflection;

using Portal.Application.ReportDocuments;

using Xunit;

using static Portal.Tests.Architecture.BoundaryProbes;

namespace Portal.Tests.Architecture;

public sealed class SourceTextTranslationTests
{
    private static readonly string[] StringStatusesAwaitingTheirOwnType =
    [
        "Portal.Application.Authentication.EmailChangeConfirmation.Status",
        "Portal.Application.ReportProjection.LoadFinishedNotice.Status",
        "Portal.Domain.Quotes.Quote.Status"
    ];

    [Fact]
    public void TheSituationOfAnIssuedReportIsAPortalConceptAndNotTheTextOfTheSource()
    {
        PropertyInfo situation = Assert.Single(typeof(LabReport).GetProperties(),
            property => property.Name is "Status" or "Situation");

        Type kind = Nullable.GetUnderlyingType(situation.PropertyType) ?? situation.PropertyType;

        Assert.True(kind.IsEnum, $"{situation.Name} e {situation.PropertyType}.");
    }

    [Fact]
    public void NoNewStatusOrSituationOfTheCoreIsRawText()
    {
        string[] raw = [.. CoreStringStatuses().Except(StringStatusesAwaitingTheirOwnType, StringComparer.Ordinal)];

        Assert.True(raw.Length == 0, string.Join(Environment.NewLine, raw));
    }

    [Fact]
    public void TheListOfPendingRawStatusesOnlyShrinks()
    {
        string[] gone = [.. StringStatusesAwaitingTheirOwnType.Except(CoreStringStatuses(), StringComparer.Ordinal)];

        Assert.True(gone.Length == 0, "Ja traduzidos, saiam da lista: " + string.Join(", ", gone));
    }

    private static IEnumerable<string> CoreStringStatuses() =>
        StringStatusesOf(new[] { "Portal.Domain", "Portal.Application" }.Select(Layer).SelectMany(VisibleTypesOf));
}
