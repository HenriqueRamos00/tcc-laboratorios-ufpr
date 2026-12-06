using System.Reflection;
using System.Text.Json.Serialization;

using Xunit;

using static Portal.Tests.Architecture.BoundaryProbes;

namespace Portal.Tests.Architecture;

public sealed class BoundaryProbeControlTests
{
    private static readonly Assembly Adapters = Layer("Portal.Adapters");

    [Fact]
    public void TheReferenceProbeFindsTheHttpClientOfTheAdapters()
    {
        Assert.Contains("System.Net.Http", InfrastructureReferencesOf(Adapters));
    }

    [Fact]
    public void TheNameProbeFindsTheExternalSystemsTheAdaptersTalkTo()
    {
        string[] names = [.. NamesSpeakingOfTechnology(Adapters)];

        Assert.Contains(names, name => Speaks(name, "Spring"));
        Assert.Contains(names, name => Speaks(name, "DbContext"));
    }

    [Fact]
    public void TheTextProbeFindsTheExternalSystemNamedInTheAdapters()
    {
        Assert.Contains(LiteralsNamingAnExternalSystem(Adapters), text => Speaks(text, "AutoLAB"));
    }

    [Fact]
    public void TheSignatureProbeFindsTheInfrastructureTypesOfTheAdapters()
    {
        Assert.Contains(InfrastructureInSignaturesOf(Adapters),
            leak => leak.EndsWith("Microsoft.EntityFrameworkCore.DbContext", StringComparison.Ordinal));
    }

    [Fact]
    public void TheSignatureProbeFindsAnInfrastructureAttribute()
    {
        Assert.Contains(InfrastructureInSignaturesOf([typeof(SerializedProbe)]),
            leak => leak.StartsWith(typeof(SerializedProbe).FullName!, StringComparison.Ordinal)
                && leak.EndsWith(typeof(JsonIgnoreAttribute).FullName!, StringComparison.Ordinal));
    }

    [Fact]
    public void TheStatusProbeFindsARawStatus()
    {
        Assert.Equal(
            [$"{typeof(SerializedProbe).FullName}.Status"],
            StringStatusesOf([typeof(SerializedProbe)]));
    }

    public sealed record SerializedProbe([property: JsonIgnore] string Status);
}
