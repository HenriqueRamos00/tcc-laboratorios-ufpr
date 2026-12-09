using Portal.Application.Quotes.Exceptions;
using Portal.Domain.Quotes;

namespace Portal.Application.Quotes.UseCases;

internal static class ClientDecisionAdmission
{
    public static void EnsureFieldsWithinTheRules(ClientDecisionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        IReadOnlyList<string> fieldsOutsideTheRules = ClientDecisionLimits.FieldsOutsideTheRules(
            request.Terms,
            request.PurchaseOrder,
            request.Justification);

        if (fieldsOutsideTheRules.Count > 0)
            throw new ClientDecisionRequestRejectedException(
                "A decisão do cliente tem campos fora da regra: " + string.Join(", ", fieldsOutsideTheRules) + ".");
    }
}
