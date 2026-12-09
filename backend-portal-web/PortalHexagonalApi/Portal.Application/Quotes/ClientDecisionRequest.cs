using Portal.Domain.Quotes;

namespace Portal.Application.Quotes;

public abstract record ClientDecisionRequest(
    ClientDecisionKind Kind,
    AcceptanceTerms? Terms = null,
    PurchaseOrderFile? PurchaseOrder = null,
    string? Justification = null);

public sealed record AuthoredClientDecisionRequest(
    ClientDecisionKind Kind,
    ClientDecisionAuthor Author,
    AcceptanceTerms? Terms = null,
    PurchaseOrderFile? PurchaseOrder = null,
    string? Justification = null)
    : ClientDecisionRequest(Kind, Terms, PurchaseOrder, Justification);

public sealed record ForwardedClientDecisionRequest(
    ClientDecisionKind Kind,
    AcceptanceTerms? Terms = null,
    PurchaseOrderFile? PurchaseOrder = null,
    string? Justification = null)
    : ClientDecisionRequest(Kind, Terms, PurchaseOrder, Justification);
