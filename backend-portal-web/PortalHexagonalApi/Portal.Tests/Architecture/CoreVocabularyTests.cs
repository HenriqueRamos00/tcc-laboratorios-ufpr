using Xunit;

using static Portal.Tests.Architecture.BoundaryProbes;

namespace Portal.Tests.Architecture;

public sealed class CoreVocabularyTests
{
    public static TheoryData<string> CoreAssemblies => new() { "Portal.Domain", "Portal.Application" };

    [Theory]
    [MemberData(nameof(CoreAssemblies))]
    public void NoNameInTheCoreSpeaksOfAnExternalSystemOrTechnology(string assemblyName)
    {
        string[] offenders = [.. NamesSpeakingOfTechnology(Layer(assemblyName))];

        Assert.True(offenders.Length == 0, string.Join(Environment.NewLine, offenders));
    }

    [Theory]
    [MemberData(nameof(CoreAssemblies))]
    public void NoTextWrittenInTheCoreNamesAnExternalSystem(string assemblyName)
    {
        string[] offenders = [.. LiteralsNamingAnExternalSystem(Layer(assemblyName))];

        Assert.True(offenders.Length == 0, string.Join(Environment.NewLine, offenders));
    }

    [Theory]
    [InlineData("SalesforceId", "Salesforce")]
    [InlineData("SpringMaximumPageSize", "Spring")]
    [InlineData("BackendLabClientDecisionRecording", "BackendLab")]
    [InlineData("IHttpClientFactory", "Http")]
    [InlineData("PortalStoreDbContext", "DbContext")]
    [InlineData("SQLServerOptions", "Sql")]
    [InlineData("System.Text.Json", "Json")]
    [InlineData("O AutoLAB deixou de entregar os arquivos", "AutoLAB")]
    [InlineData("Falha no AUTOLAB.", "AutoLAB")]
    [InlineData("A fonte backend-lab respondeu", "Backend Lab")]
    [InlineData("Consulta ao SQL Server", "SQL Server")]
    public void ATermIsFoundAsAWholeWordOfTheName(string text, string term)
    {
        Assert.True(Speaks(text, term));
    }

    [Theory]
    [InlineData("Veja https://exemplo.test/laudos", "Http")]
    [InlineData("Offspring", "Spring")]
    [InlineData("Springfield", "Spring")]
    [InlineData("JsonlessRecord", "Json")]
    [InlineData("Sqlite", "Sql")]
    [InlineData("MySqlish", "Sql")]
    public void APieceOfAnotherWordIsNotTheTerm(string text, string term)
    {
        Assert.False(Speaks(text, term));
    }
}
