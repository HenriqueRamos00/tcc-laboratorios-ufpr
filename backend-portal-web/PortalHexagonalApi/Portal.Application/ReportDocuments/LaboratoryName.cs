namespace Portal.Application.ReportDocuments;

public static class LaboratoryName
{
    public static string? Stated(string? name)
    {
        return string.IsNullOrWhiteSpace(name) ? null : name.Trim();
    }

    public static bool Matches(string? name, string wanted)
    {
        return Stated(name) is string stated
            && string.Equals(stated, wanted.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    public static IReadOnlyList<string> Distinct(IEnumerable<string?> names)
    {
        ArgumentNullException.ThrowIfNull(names);

        return [.. names
            .Select(Stated)
            .OfType<string>()
            .GroupBy(name => name, StringComparer.OrdinalIgnoreCase)
            .Select(spellings => spellings.Min(StringComparer.Ordinal)!)
            .Order(StringComparer.OrdinalIgnoreCase)];
    }
}
