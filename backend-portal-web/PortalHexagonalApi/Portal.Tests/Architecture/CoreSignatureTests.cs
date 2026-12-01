using Xunit;

using static Portal.Tests.Architecture.BoundaryProbes;

namespace Portal.Tests.Architecture;

public sealed class CoreSignatureTests
{
    public static TheoryData<string> CoreAssemblies => new() { "Portal.Domain", "Portal.Application" };

    [Theory]
    [MemberData(nameof(CoreAssemblies))]
    public void NoSignatureOfTheCoreCarriesAnInfrastructureTypeOrAttribute(string assemblyName)
    {
        string[] leaks = [.. InfrastructureInSignaturesOf(Layer(assemblyName))];

        Assert.True(leaks.Length == 0, string.Join(Environment.NewLine, leaks));
    }
}
