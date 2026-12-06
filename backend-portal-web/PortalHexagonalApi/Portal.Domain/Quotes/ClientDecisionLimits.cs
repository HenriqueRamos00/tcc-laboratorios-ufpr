using System.Text.RegularExpressions;

using Portal.Domain.Companies;

namespace Portal.Domain.Quotes;

public static partial class ClientDecisionLimits
{
    public const int PersonName = 150;
    public const int CompanyName = 150;
    public const int Email = 254;
    public const int MinInvoiceEmails = 2;
    public const int MaxInvoiceEmails = 5;
    public const int StateRegistration = 14;
    public const int Street = 150;
    public const int City = 60;
    public const int State = 2;
    public const int District = 60;
    public const int PostalCode = 8;
    public const int Phone = 15;
    public const int JobTitle = 100;
    public const int Department = 100;
    public const int FileName = 255;
    public const int Justification = 1000;

    public static bool IsState(string value) => StateFormat().IsMatch(value);

    public static bool IsPostalCode(string value) => PostalCodeFormat().IsMatch(value);

    public static bool IsPhone(string value) => PhoneFormat().IsMatch(value);

    public static IReadOnlyList<string> FieldsOutsideTheRules(
        AcceptanceTerms? terms,
        PurchaseOrderFile? purchaseOrder,
        string? justification)
    {
        List<string> fieldsOutsideTheRules = [];

        Require((justification?.Length ?? 0) <= Justification, "justification");
        Require(purchaseOrder is null || purchaseOrder.FileName.Length is > 0 and <= FileName, "purchaseOrder.fileName");

        if (terms is not null)
        {
            BillingAddress billing = terms.Billing;
            AcceptanceApproval approval = terms.Approval;

            Require(IsFilledWithin(billing.Company, CompanyName), "billing.company");
            Require(CompanyRegistration.IsCnpj(billing.Cnpj), "billing.cnpj");
            Require(FitsWithin(billing.StateRegistration, StateRegistration), "billing.stateRegistration");
            Require(IsFilledWithin(billing.Street, Street), "billing.street");
            Require(IsFilledWithin(billing.City, City), "billing.city");
            Require(billing.State is { } state && IsState(state), "billing.state");
            Require(FitsWithin(billing.District, District), "billing.district");
            Require(billing.PostalCode is { } postalCode && IsPostalCode(postalCode), "billing.postalCode");
            Require(FitsWithin(billing.Contact, PersonName), "billing.contact");
            Require(string.IsNullOrEmpty(billing.Phone) || IsPhone(billing.Phone), "billing.phone");
            Require(AreValidInvoiceEmails(billing.InvoiceEmails), "billing.invoiceEmails");
            Require(IsFilledWithin(approval.RequesterName, PersonName), "approval.requesterName");
            Require(IsFilledWithin(approval.ResponsibleName, PersonName), "approval.responsibleName");
            Require(IsFilledWithin(approval.JobTitle, JobTitle), "approval.jobTitle");
            Require(FitsWithin(approval.Department, Department), "approval.department");
            Require(IsResultsEmailUsable(approval), "approval.resultsEmail");
        }

        return fieldsOutsideTheRules;

        void Require(bool respected, string field)
        {
            if (!respected) fieldsOutsideTheRules.Add(field);
        }
    }

    private static bool IsResultsEmailUsable(AcceptanceApproval approval) =>
        FitsWithin(approval.ResultsEmail, Email)
        && (!approval.AllowsResultsByEmail || !string.IsNullOrWhiteSpace(approval.ResultsEmail));

    private static bool AreValidInvoiceEmails(IReadOnlyList<string>? emails) =>
        emails is { Count: >= MinInvoiceEmails and <= MaxInvoiceEmails }
        && emails.All(email => IsFilledWithin(email, Email))
        && emails.Distinct(StringComparer.OrdinalIgnoreCase).Count() == emails.Count;

    private static bool IsFilledWithin(string? value, int maxLength) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= maxLength;

    private static bool FitsWithin(string? value, int maxLength) => (value?.Length ?? 0) <= maxLength;

    [GeneratedRegex(@"\A[A-Za-z]{2}\z", RegexOptions.CultureInvariant)]
    private static partial Regex StateFormat();

    [GeneratedRegex(@"\A[0-9]{8}\z", RegexOptions.CultureInvariant)]
    private static partial Regex PostalCodeFormat();

    [GeneratedRegex(@"\A[0-9]{10,15}\z", RegexOptions.CultureInvariant)]
    private static partial Regex PhoneFormat();
}
