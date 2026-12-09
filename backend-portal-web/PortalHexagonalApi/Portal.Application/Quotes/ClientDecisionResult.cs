using Portal.Domain.Quotes;

namespace Portal.Application.Quotes;

public enum ClientDecisionOutcome
{
    Recorded,
    QuoteNotFound,
    NotAllowed
}

public sealed record ClientDecisionReceipt(Guid Id, ClientDecisionKind Kind, DateTimeOffset RecordedAt);

public sealed record ClientDecisionResult(
    ClientDecisionOutcome Outcome,
    ClientDecision? Decision = null,
    ClientDecisionReceipt? Receipt = null);
