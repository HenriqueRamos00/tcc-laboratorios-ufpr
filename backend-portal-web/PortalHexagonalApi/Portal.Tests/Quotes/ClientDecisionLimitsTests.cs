using Portal.Domain.Companies;
using Portal.Domain.Quotes;

using Xunit;

namespace Portal.Tests.Quotes;

public sealed class ClientDecisionLimitsTests
{
    [Fact]
    public void ADecisionWithoutTermsOrJustificationIsAdmitted()
    {
        Assert.Empty(ClientDecisionLimits.FieldsOutsideTheRules(null, null, null));
    }

    [Fact]
    public void CompleteTermsAreAdmitted()
    {
        Assert.Empty(ClientDecisionLimits.FieldsOutsideTheRules(Terms(), null, null));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    public void TheNumberOfInvoiceEmailsIsARuleOfTheBusiness(int count)
    {
        string[] emails = [.. Enumerable.Range(1, count).Select(index => $"fiscal{index}@empresa.test")];

        Assert.Equal(["billing.invoiceEmails"], ClientDecisionLimits.FieldsOutsideTheRules(Terms(invoiceEmails: emails), null, null));
    }

    [Fact]
    public void TheSameInvoiceEmailTwiceIsNotAdmitted()
    {
        Assert.Equal(
            ["billing.invoiceEmails"],
            ClientDecisionLimits.FieldsOutsideTheRules(Terms(invoiceEmails: ["fiscal@empresa.test", "FISCAL@empresa.test"]), null, null));
    }

    [Fact]
    public void EveryFieldOutsideTheRulesIsNamed()
    {
        AcceptanceTerms terms = Terms(
            requesterName: new string('a', ClientDecisionLimits.PersonName + 1),
            cnpj: "1234",
            phone: "123");

        Assert.Equal(
            ["billing.cnpj", "billing.phone", "approval.requesterName"],
            ClientDecisionLimits.FieldsOutsideTheRules(terms, null, null));
    }

    [Fact]
    public void AllowingResultsByEmailNeedsTheEmail()
    {
        Assert.Equal(["approval.resultsEmail"], ClientDecisionLimits.FieldsOutsideTheRules(Terms(allowsResultsByEmail: true), null, null));
    }

    [Fact]
    public void TheJustificationIsAdmittedUpToItsLimit()
    {
        Assert.Empty(ClientDecisionLimits.FieldsOutsideTheRules(null, null, new string('a', ClientDecisionLimits.Justification)));
        Assert.Equal(
            ["justification"],
            ClientDecisionLimits.FieldsOutsideTheRules(null, null, new string('a', ClientDecisionLimits.Justification + 1)));
    }

    [Fact]
    public void ThePurchaseOrderFileNameIsAdmittedUpToItsLimit()
    {
        PurchaseOrderFile fits = new(new string('a', ClientDecisionLimits.FileName - 4) + ".pdf", [1]);
        PurchaseOrderFile tooLong = new(new string('a', ClientDecisionLimits.FileName - 3) + ".pdf", [1]);

        Assert.Empty(ClientDecisionLimits.FieldsOutsideTheRules(null, fits, null));
        Assert.Equal(["purchaseOrder.fileName"], ClientDecisionLimits.FieldsOutsideTheRules(null, tooLong, null));
    }

    [Theory]
    [InlineData("12345678000190", true)]
    [InlineData("12ABC34501DE35", true)]
    [InlineData("1234567800019", false)]
    [InlineData("123456780001A0", false)]
    [InlineData("12.345.678/0001-90", false)]
    public void TheCnpjFormatIsARuleOfTheCompanyRegistration(string cnpj, bool wellFormed)
    {
        Assert.Equal(wellFormed, CompanyRegistration.IsCnpj(cnpj));
    }

    private static AcceptanceTerms Terms(
        IReadOnlyList<string>? invoiceEmails = null,
        string requesterName = "Solicitante",
        bool allowsResultsByEmail = false,
        string cnpj = "12345678901234",
        string phone = "41999999999") => new(
        new BillingAddress("Empresa", cnpj, "", "Rua", "Curitiba", "PR", "Centro",
            "80000000", "Contato", phone, invoiceEmails ?? ["fiscal@empresa.test", "financeiro@empresa.test"]),
        new AcceptanceApproval(requesterName, "Responsável", "Cargo", "Setor", new DateOnly(2026, 11, 20),
            allowsResultsByEmail, ""));
}
