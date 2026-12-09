using Portal.Application.Quotes.Exceptions;
using Portal.Application.Quotes.Ports.Inbound;
using Portal.Application.Quotes.Ports.Outbound;
using Portal.Domain.Quotes;

namespace Portal.Application.Quotes.UseCases;

public sealed class ForwardedClientDecisionRecording(
    IClientDecisionSubmission submission,
    TimeProvider time) : IForRecordingClientDecisions
{
    public async Task<ClientDecisionResult> RecordAsync(
        string quoteId,
        ClientDecisionRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request is not ForwardedClientDecisionRequest forwardedRequest)
            return new ClientDecisionResult(ClientDecisionOutcome.NotAllowed);

        if (request.Kind is not (
            ClientDecisionKind.Acceptance or ClientDecisionKind.PurchaseOrder or ClientDecisionKind.Rejection))
            return new ClientDecisionResult(ClientDecisionOutcome.NotAllowed);

        if (request.Kind == ClientDecisionKind.Acceptance && request.Terms is null)
            throw new ClientDecisionRequestRejectedException("O termo de aceite está incompleto.");

        if (request.Kind == ClientDecisionKind.PurchaseOrder && request.PurchaseOrder is null)
            throw new ClientDecisionRequestRejectedException("Envie a ordem de compra.");

        ClientDecisionAdmission.EnsureFieldsWithinTheRules(request);

        ClientDecisionOutcome outcome = await submission.SubmitAsync(quoteId, forwardedRequest, cancellationToken);
        if (outcome != ClientDecisionOutcome.Recorded)
            return new ClientDecisionResult(outcome);

        ClientDecisionReceipt receipt = new(Guid.NewGuid(), request.Kind, time.GetUtcNow());
        return new ClientDecisionResult(ClientDecisionOutcome.Recorded, Receipt: receipt);
    }
}
