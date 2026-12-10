using Portal.Domain.Quotes;

namespace Portal.Application.Quotes.Ports.Outbound;

public interface IClientDecisionRepository
{
    Task AddAsync(ClientDecision decision, CancellationToken cancellationToken);

    Task<IReadOnlyList<ClientDecision>> GetSummariesOfQuotesAsync(
        IReadOnlyCollection<string> quoteIds,
        CancellationToken cancellationToken);
}
