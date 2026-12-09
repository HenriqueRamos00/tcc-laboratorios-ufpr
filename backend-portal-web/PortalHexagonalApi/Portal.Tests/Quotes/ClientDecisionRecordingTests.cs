using Portal.Application.Paging;
using Portal.Application.Quotes;
using Portal.Application.Quotes.Exceptions;
using Portal.Application.Quotes.Ports.Inbound;
using Portal.Application.Quotes.UseCases;
using Portal.Domain.Quotes;

using Xunit;

namespace Portal.Tests.Quotes;

public sealed class ClientDecisionRecordingTests
{
    private static readonly ClientDecisionAuthor Author = new("42", "Marina Costa", "marina@empresa.com");

    [Fact]
    public async Task OrcamentoForaDoAlcanceDoClienteNaoGravaNada()
    {
        InMemoryClientDecisionRepository store = new();
        ClientDecisionRecording recording = new(new OneQuote(null), store, TimeProvider.System);

        ClientDecisionResult result = await recording.RecordAsync(
            "quote-x", new AuthoredClientDecisionRequest(ClientDecisionKind.Acceptance, Author), CancellationToken.None);

        Assert.Equal(ClientDecisionOutcome.QuoteNotFound, result.Outcome);
        Assert.Empty(store.Recorded);
    }

    [Fact]
    public async Task GravaComAutorEHorarioEUmSegundoAceiteViraConflito()
    {
        InMemoryClientDecisionRepository store = new();
        DateTimeOffset now = new(2026, 11, 15, 12, 0, 0, TimeSpan.Zero);
        ClientDecisionRecording recording = new(new OneQuote(QuoteAt("Negociação")), store, new FixedTime(now));

        ClientDecisionResult first = await recording.RecordAsync(
            "quote-3", new AuthoredClientDecisionRequest(ClientDecisionKind.Acceptance, Author), CancellationToken.None);
        ClientDecisionResult second = await recording.RecordAsync(
            "quote-3", new AuthoredClientDecisionRequest(ClientDecisionKind.PurchaseOrder, Author), CancellationToken.None);

        Assert.Equal(ClientDecisionOutcome.Recorded, first.Outcome);
        ClientDecision saved = Assert.Single(store.Recorded);
        Assert.Equal(("quote-3", "EAQ_2026_45484_V_1", Author, now), (saved.QuoteId, saved.QuoteCode, saved.Author, saved.RecordedAt));
        Assert.Equal(ClientDecisionOutcome.NotAllowed, second.Outcome);
    }

    [Fact]
    public async Task EnvioDaAmostraAntesDoAceiteNaoEPermitido()
    {
        InMemoryClientDecisionRepository store = new();
        ClientDecisionRecording recording = new(new OneQuote(QuoteAt("Negociação")), store, TimeProvider.System);

        ClientDecisionResult result = await recording.RecordAsync(
            "quote-3", new AuthoredClientDecisionRequest(ClientDecisionKind.SampleShipment, Author), CancellationToken.None);

        Assert.Equal(ClientDecisionOutcome.NotAllowed, result.Outcome);
        Assert.Empty(store.Recorded);
    }

    [Fact]
    public async Task PedidoEncaminhadoNaoPodeSerGravadoPeloFluxoLactec()
    {
        InMemoryClientDecisionRepository store = new();
        ClientDecisionRecording recording = new(new OneQuote(QuoteAt("Negociação")), store, TimeProvider.System);

        await Assert.ThrowsAsync<ArgumentException>(() => recording.RecordAsync(
            "quote-3", new ForwardedClientDecisionRequest(ClientDecisionKind.Acceptance), CancellationToken.None));

        Assert.Empty(store.Recorded);
    }

    [Fact]
    public async Task TermoForaDosLimitesDoNegocioNaoChegaAoArmazenamento()
    {
        InMemoryClientDecisionRepository store = new();
        ClientDecisionRecording recording = new(new OneQuote(QuoteAt("Negociação")), store, TimeProvider.System);
        AcceptanceTerms oneInvoiceEmail = new(
            new BillingAddress("Empresa", "12345678901234", "", "Rua", "Curitiba", "PR", "Centro",
                "80000000", "Contato", "41999999999", ["fiscal@empresa.test"]),
            new AcceptanceApproval("Solicitante", "Responsável", "Cargo", "Setor", new DateOnly(2026, 11, 20),
                false, ""));

        ClientDecisionRequestRejectedException rejected =
            await Assert.ThrowsAsync<ClientDecisionRequestRejectedException>(() => recording.RecordAsync(
                "quote-3",
                new AuthoredClientDecisionRequest(ClientDecisionKind.Acceptance, Author, Terms: oneInvoiceEmail),
                CancellationToken.None));

        Assert.Contains("billing.invoiceEmails", rejected.Message, StringComparison.Ordinal);

        Assert.Empty(store.Recorded);
    }

    [Fact]
    public async Task JustificativaAcimaDoLimiteDoNegocioNaoChegaAoArmazenamento()
    {
        InMemoryClientDecisionRepository store = new();
        ClientDecisionRecording recording = new(new OneQuote(QuoteAt("Negociação")), store, TimeProvider.System);

        await Assert.ThrowsAsync<ClientDecisionRequestRejectedException>(() => recording.RecordAsync(
            "quote-3",
            new AuthoredClientDecisionRequest(ClientDecisionKind.Rejection, Author, Justification: new string('a', ClientDecisionLimits.Justification + 1)),
            CancellationToken.None));

        Assert.Empty(store.Recorded);
    }

    private static QuoteWithLaboratoryStage QuoteAt(string stage) => new(
        new Quote(
            id: "quote-3", opportunityId: "opportunity-3", code: "EAQ_2026_45484_V_1", name: "Proposta",
            status: "Pendente", stage: stage, description: "Teste", companyName: "EMPRESA DE ENERGIA",
            externalContactName: "Comercial", externalContactEmail: "comercial@example.com",
            totalPrice: 100m, createdDate: null),
        null);

    private sealed class OneQuote(QuoteWithLaboratoryStage? quote) : IForConsultingQuotes
    {
        public Task<Page<QuoteWithLaboratoryStage>> GetQuotesAsync(PageRequest page, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<QuoteWithLaboratoryStage?> GetQuoteByIdAsync(string id, CancellationToken cancellationToken) =>
            Task.FromResult(quote?.Quote.Id == id ? quote : null);

        public Task<byte[]?> GetDocumentAsync(string id, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
