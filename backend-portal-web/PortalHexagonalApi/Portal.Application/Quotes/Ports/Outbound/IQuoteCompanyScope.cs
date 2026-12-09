namespace Portal.Application.Quotes.Ports.Outbound;

public interface IQuoteCompanyScope
{
    IReadOnlyList<string> CompanyCnpjs { get; }
}
