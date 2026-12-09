namespace Portal.Application.Quotes.Ports.Outbound;

public interface IClientDecisionSubmission
{
    Task<ClientDecisionOutcome> SubmitAsync(
        string quoteId,
        ForwardedClientDecisionRequest request,
        CancellationToken cancellationToken);
}
