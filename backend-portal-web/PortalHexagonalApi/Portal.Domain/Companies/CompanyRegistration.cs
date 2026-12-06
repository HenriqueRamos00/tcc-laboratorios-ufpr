using System.Text.RegularExpressions;

namespace Portal.Domain.Companies;

public static partial class CompanyRegistration
{
    public const int CnpjLength = 14;

    public static bool IsCnpj(string? value) => value is not null && CnpjFormat().IsMatch(value);

    [GeneratedRegex(@"\A[A-Za-z0-9]{12}[0-9]{2}\z", RegexOptions.CultureInvariant)]
    private static partial Regex CnpjFormat();
}
