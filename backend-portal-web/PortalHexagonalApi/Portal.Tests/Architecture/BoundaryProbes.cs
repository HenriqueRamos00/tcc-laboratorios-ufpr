using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Portal.Tests.Architecture;

internal static partial class BoundaryProbes
{
    public static readonly string[] TechnologyTermsInNames =
    [
        "Spring",
        "Salesforce",
        "Soql",
        "AutoLab",
        "BackendLab",
        "BackendAuth",
        "Sql",
        "EntityFramework",
        "DbContext",
        "DbSet",
        "Http",
        "Https",
        "Json"
    ];

    public static readonly string[] ExternalSystemsInText =
    [
        "Spring",
        "Salesforce",
        "AutoLAB",
        "Backend Lab",
        "Backend Auth",
        "SQL Server",
        "Entity Framework"
    ];

    public static readonly string[] InfrastructureAssemblyPrefixes =
    [
        "Microsoft.AspNetCore",
        "Microsoft.EntityFrameworkCore",
        "Microsoft.Extensions",
        "Microsoft.Data",
        "Microsoft.IdentityModel",
        "System.Data",
        "System.Net.Http",
        "System.Text.Json",
        "QuestPDF",
        "UglyToad.PdfPig"
    ];

    public static readonly string[] InfrastructureNamespacePrefixes =
    [
        "Microsoft.AspNetCore",
        "Microsoft.EntityFrameworkCore",
        "Microsoft.Extensions",
        "Microsoft.Data",
        "Microsoft.IdentityModel",
        "System.Data",
        "System.Net",
        "System.Text.Json",
        "QuestPDF",
        "UglyToad"
    ];

    private const BindingFlags Declared =
        BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic
        | BindingFlags.Instance | BindingFlags.Static;

    public static Assembly Layer(string assemblyName) => Assembly.Load(new AssemblyName(assemblyName));

    public static IEnumerable<string> ReferencesOf(Assembly assembly) =>
        assembly.GetReferencedAssemblies()
            .Select(reference => reference.Name ?? string.Empty)
            .Order(StringComparer.Ordinal);

    public static IEnumerable<string> InfrastructureReferencesOf(Assembly assembly) =>
        ReferencesOf(assembly).Where(reference => InfrastructureAssemblyPrefixes.Any(prefix =>
            reference.Equals(prefix, StringComparison.Ordinal)
            || reference.StartsWith(prefix + ".", StringComparison.Ordinal)));

    public static bool Speaks(string text, string term)
    {
        string wanted = string.Concat(term.Where(char.IsLetterOrDigit)).ToUpperInvariant();
        string[] words = [.. Word().Matches(text).Select(match => match.Value.ToUpperInvariant())];

        for (int first = 0; first < words.Length; first++)
        {
            string joined = string.Empty;

            for (int last = first; last < words.Length && joined.Length < wanted.Length; last++)
            {
                joined += words[last];

                if (joined == wanted) return true;
            }
        }

        return false;
    }

    public static IEnumerable<string> NamesSpeakingOfTechnology(Assembly assembly) =>
        NamesDeclaredIn(assembly)
            .Where(name => TechnologyTermsInNames.Any(term => Speaks(name, term)))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);

    public static IEnumerable<string> LiteralsNamingAnExternalSystem(Assembly assembly) =>
        LiteralsOf(assembly)
            .Where(text => ExternalSystemsInText.Any(term => Speaks(text, term)))
            .Order(StringComparer.Ordinal);

    public static IEnumerable<string> InfrastructureInSignaturesOf(Assembly assembly) =>
        InfrastructureInSignaturesOf(TypesOf(assembly));

    public static IEnumerable<string> InfrastructureInSignaturesOf(IEnumerable<Type> types) =>
        types
            .SelectMany(type => SignatureTypesOf(type).Select(used => (type, used)))
            .Where(pair => pair.used.Namespace is string space
                && InfrastructureNamespacePrefixes.Any(prefix =>
                    space.Equals(prefix, StringComparison.Ordinal)
                    || space.StartsWith(prefix + ".", StringComparison.Ordinal)))
            .Select(pair => $"{pair.type.FullName} -> {pair.used.FullName}")
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);

    public static IEnumerable<string> StringStatusesOf(IEnumerable<Type> types) =>
        types
            .SelectMany(type => type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(property => property.PropertyType == typeof(string))
                .Where(property => property.Name.Contains("Status", StringComparison.Ordinal)
                    || property.Name.Contains("Situation", StringComparison.Ordinal))
                .Select(property => $"{type.FullName}.{property.Name}"))
            .Order(StringComparer.Ordinal);

    public static IEnumerable<Type> VisibleTypesOf(Assembly assembly) => TypesOf(assembly).Where(type => type.IsVisible);

    private static IEnumerable<Type> TypesOf(Assembly assembly) =>
        assembly.GetTypes().Where(type => !IsGenerated(type));

    private static IEnumerable<string> NamesDeclaredIn(Assembly assembly)
    {
        foreach (Type type in TypesOf(assembly))
        {
            yield return type.FullName ?? type.Name;

            foreach (MemberInfo member in type.GetMembers(Declared).Where(member => !IsGenerated(member)))
            {
                yield return $"{type.Name}.{member.Name}";

                if (member is MethodBase method)
                {
                    foreach (ParameterInfo parameter in method.GetParameters())
                        yield return $"{type.Name}.{member.Name}({parameter.Name})";
                }
            }
        }
    }

    private static bool IsGenerated(MemberInfo member) =>
        member.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)
        || member.Name.Contains('<', StringComparison.Ordinal);

    private static IEnumerable<string> LiteralsOf(Assembly assembly)
    {
        using FileStream file = File.OpenRead(assembly.Location);
        using PEReader image = new(file);
        MetadataReader metadata = image.GetMetadataReader();
        List<string> literals = [];

        for (UserStringHandle handle = metadata.GetNextHandle(MetadataTokens.UserStringHandle(0));
             !handle.IsNil;
             handle = metadata.GetNextHandle(handle))
            literals.Add(metadata.GetUserString(handle));

        return literals;
    }

    private static IEnumerable<Type> SignatureTypesOf(Type type)
    {
        IEnumerable<Type> used = type.GetInterfaces()
            .Concat(type.BaseType is null ? [] : [type.BaseType])
            .Concat(AttributesOf(type))
            .Concat(type.GetFields(Declared).SelectMany(field => AttributesOf(field).Append(field.FieldType)))
            .Concat(type.GetProperties(Declared).SelectMany(property =>
                AttributesOf(property).Append(property.PropertyType)))
            .Concat(type.GetConstructors(Declared).SelectMany(constructor => ParametersOf(constructor)))
            .Concat(type.GetMethods(Declared).SelectMany(method =>
                AttributesOf(method).Concat(ParametersOf(method)).Append(method.ReturnType)));

        return used.SelectMany(Unwrapped);
    }

    private static IEnumerable<Type> ParametersOf(MethodBase method) =>
        method.GetParameters().SelectMany(parameter => AttributesOf(parameter).Append(parameter.ParameterType));

    private static IEnumerable<Type> AttributesOf(MemberInfo member) =>
        member.CustomAttributes.Select(attribute => attribute.AttributeType);

    private static IEnumerable<Type> AttributesOf(ParameterInfo parameter) =>
        parameter.CustomAttributes.Select(attribute => attribute.AttributeType);

    private static IEnumerable<Type> Unwrapped(Type type)
    {
        if (type.HasElementType && type.GetElementType() is Type element)
            return Unwrapped(element);

        return type.IsGenericType
            ? type.GetGenericArguments().SelectMany(Unwrapped).Prepend(type)
            : [type];
    }

    [GeneratedRegex(@"\p{Lu}+(?=\p{Lu}\p{Ll})|\p{Lu}?\p{Ll}+|\p{Lu}+|\d+", RegexOptions.CultureInvariant)]
    private static partial Regex Word();
}
