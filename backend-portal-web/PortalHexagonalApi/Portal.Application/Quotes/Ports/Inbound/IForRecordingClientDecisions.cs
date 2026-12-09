namespace Portal.Application.Quotes.Ports.Inbound;

public interface IForRecordingClientDecisions
{
    Task<ClientDecisionResult> RecordAsync(
        string quoteId,
        ClientDecisionRequest request,
        CancellationToken cancellationToken);
}
