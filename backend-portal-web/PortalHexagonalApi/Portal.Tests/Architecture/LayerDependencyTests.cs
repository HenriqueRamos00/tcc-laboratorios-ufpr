using Xunit;

using static Portal.Tests.Architecture.BoundaryProbes;

namespace Portal.Tests.Architecture;

public sealed class LayerDependencyTests
{
    public static TheoryData<string> CoreAssemblies => new() { "Portal.Domain", "Portal.Application" };

    public static TheoryData<string, string[]> PermittedPortalReferences => new()
    {
        { "Portal.Domain", [] },
        { "Portal.Application", ["Portal.Domain"] }
    };

    [Theory]
    [MemberData(nameof(PermittedPortalReferences))]
    public void TheCoreDependsOnlyOnTheBaseLibraryAndTheLayersInsideIt(string assemblyName, string[] permitted)
    {
        string[] outside = [.. ReferencesOf(Layer(assemblyName))
            .Where(reference => !IsBaseLibrary(reference) && !permitted.Contains(reference, StringComparer.Ordinal))];

        Assert.True(outside.Length == 0, string.Join(Environment.NewLine, outside));
    }

    [Fact]
    public void TheAdaptersDoNotKnowTheApiThatDrivesTheApplication()
    {
        Assert.DoesNotContain("Portal.Api", ReferencesOf(Layer("Portal.Adapters")));
    }

    [Theory]
    [MemberData(nameof(CoreAssemblies))]
    public void TheCoreReferencesNoInfrastructurePackage(string assemblyName)
    {
        string[] infrastructure = [.. InfrastructureReferencesOf(Layer(assemblyName))];

        Assert.True(infrastructure.Length == 0, string.Join(Environment.NewLine, infrastructure));
    }

    private static bool IsBaseLibrary(string reference) =>
        reference is "System" or "netstandard" or "mscorlib"
        || reference.StartsWith("System.", StringComparison.Ordinal);
}
