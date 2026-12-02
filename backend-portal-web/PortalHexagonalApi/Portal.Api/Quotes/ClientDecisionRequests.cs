using System.Net.Mail;
using System.Text;

using Portal.Domain.Companies;
using Portal.Domain.Quotes;

namespace Portal.Api.Quotes;

public sealed record BillingAddressRequest(
    string? Company,
    string? Cnpj,
    string? StateRegistration,
    string? Street,
    string? City,
    string? State,
    string? District,
    string? PostalCode,
    string? Contact,
    string? Phone,
    IReadOnlyList<string?>? InvoiceEmails);

public sealed record AcceptanceApprovalRequest(
    string? RequesterName,
    string? ResponsibleName,
    string? JobTitle,
    string? Department,
    DateOnly? Date,
    bool AllowsResultsByEmail,
    string? ResultsEmail);

public sealed record AcceptanceTermsRequest(BillingAddressRequest? Billing, AcceptanceApprovalRequest? Approval)
{
    public bool TryToTerms(out AcceptanceTerms terms, out string problem)
    {
        terms = null!;
        List<string> problems = [];

        if (Billing is null || Approval is null)
        {
            problem = "O termo precisa dos blocos billing e approval.";
            return false;
        }

        string company = Required(Billing.Company, "billing.company", ClientDecisionLimits.CompanyName, problems);
        string cnpj = Formatted(Billing.Cnpj, "billing.cnpj", CompanyRegistration.IsCnpj, required: true, problems).ToUpperInvariant();
        string street = Required(Billing.Street, "billing.street", ClientDecisionLimits.Street, problems);
        string city = Required(Billing.City, "billing.city", ClientDecisionLimits.City, problems);
        string state = Formatted(Billing.State, "billing.state", ClientDecisionLimits.IsState, required: true, problems).ToUpperInvariant();
        string postalCode = Formatted(Billing.PostalCode, "billing.postalCode", ClientDecisionLimits.IsPostalCode, required: true, problems);
        string requesterName = Required(Approval.RequesterName, "approval.requesterName", ClientDecisionLimits.PersonName, problems);
        string responsibleName = Required(Approval.ResponsibleName, "approval.responsibleName", ClientDecisionLimits.PersonName, problems);
        string jobTitle = Required(Approval.JobTitle, "approval.jobTitle", ClientDecisionLimits.JobTitle, problems);
        string resultsEmail = Optional(Approval.ResultsEmail, "approval.resultsEmail", ClientDecisionLimits.Email, problems);

        if (Approval.Date is null) problems.Add("approval.date");
        if (Approval.AllowsResultsByEmail && resultsEmail.Length == 0) problems.Add("approval.resultsEmail");
        if (resultsEmail.Length > 0 && !IsEmail(resultsEmail)) problems.Add("approval.resultsEmail");

        BillingAddress billing = new(
            company,
            cnpj,
            UnmaskedUpTo(Billing.StateRegistration, "billing.stateRegistration", ClientDecisionLimits.StateRegistration, problems),
            street,
            city,
            state,
            Optional(Billing.District, "billing.district", ClientDecisionLimits.District, problems),
            postalCode,
            Optional(Billing.Contact, "billing.contact", ClientDecisionLimits.PersonName, problems),
            Formatted(Billing.Phone, "billing.phone", ClientDecisionLimits.IsPhone, required: false, problems),
            InvoiceEmailList(Billing.InvoiceEmails, problems));

        AcceptanceApproval approval = new(
            requesterName,
            responsibleName,
            jobTitle,
            Optional(Approval.Department, "approval.department", ClientDecisionLimits.Department, problems),
            Approval.Date ?? default,
            Approval.AllowsResultsByEmail,
            resultsEmail);

        if (problems.Count > 0)
        {
            problem = "Campos ausentes ou invalidos: " + string.Join(", ", problems.Distinct()) + ".";
            return false;
        }

        terms = new AcceptanceTerms(billing, approval);
        problem = string.Empty;
        return true;
    }

    private static IReadOnlyList<string> InvoiceEmailList(IReadOnlyList<string?>? values, List<string> problems)
    {
        const string field = "billing.invoiceEmails";
        List<string> emails = [.. (values ?? []).Select(value => value?.Trim() ?? string.Empty)];

        if (emails.Count is < ClientDecisionLimits.MinInvoiceEmails or > ClientDecisionLimits.MaxInvoiceEmails) problems.Add(field);

        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        for (int position = 0; position < emails.Count; position++)
        {
            string email = emails[position];
            if (email.Length > ClientDecisionLimits.Email || !IsEmail(email) || !seen.Add(email))
                problems.Add($"{field}[{position}]");
        }

        return emails;
    }

    private static bool IsEmail(string value) =>
        Ascii.IsValid(value)
        && MailAddress.TryCreate(value, out MailAddress? parsed)
        && string.Equals(parsed.Address, value, StringComparison.OrdinalIgnoreCase);

    private static string Formatted(string? value, string field, Func<string, bool> isWellFormed, bool required, List<string> problems)
    {
        string unmasked = Unmasked(value);
        if ((required || unmasked.Length > 0) && !isWellFormed(unmasked)) problems.Add(field);
        return unmasked;
    }

    private static string UnmaskedUpTo(string? value, string field, int maxLength, List<string> problems)
    {
        string unmasked = Unmasked(value).ToUpperInvariant();
        if (unmasked.Length > maxLength) problems.Add(field);
        return unmasked;
    }

    private static string Unmasked(string? value) =>
        string.Concat((value ?? string.Empty).Where(char.IsAsciiLetterOrDigit));

    private static string Required(string? value, string field, int maxLength, List<string> problems)
    {
        string trimmed = value?.Trim() ?? string.Empty;
        if (trimmed.Length == 0 || trimmed.Length > maxLength) problems.Add(field);
        return trimmed;
    }

    private static string Optional(string? value, string field, int maxLength, List<string> problems)
    {
        string trimmed = value?.Trim() ?? string.Empty;
        if (trimmed.Length > maxLength) problems.Add(field);
        return trimmed;
    }
}

public sealed record RejectionRequest(string? Justification);
