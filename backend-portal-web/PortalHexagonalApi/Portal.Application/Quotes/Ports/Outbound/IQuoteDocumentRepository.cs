namespace Portal.Application.Quotes.Ports.Outbound;

public interface IQuoteDocumentRepository
{
    Task<byte[]?> GetDocumentAsync(string quoteId, CancellationToken cancellationToken);
}
