using Portal.Application.Quotes;
using Portal.Application.Quotes.Exceptions;
using Portal.Application.Quotes.Ports.Outbound;
using Portal.Application.Quotes.UseCases;
using Portal.Domain.Quotes;

using Xunit;

namespace Portal.Tests.Quotes;

public sealed class ForwardedClientDecisionRecordingTests
{
    [Fact]
    public async Task AceiteEncaminhaAoSpringESoRetornaReciboDepoisDaConfirmacao()
    {
        DateTimeOffset recordedAt = new(2026, 11, 20, 14, 30, 0, TimeSpan.FromHours(-3));
        Submission submission = new(ClientDecisionOutcome.Recorded);
        ForwardedClientDecisionRecording recording = new(submission, new FixedTime(recordedAt));

        ClientDecisionResult result = await recording.RecordAsync(
            "42",
            new ForwardedClientDecisionRequest(ClientDecisionKind.Acceptance, new AcceptanceTerms(
                new BillingAddress("Empresa", "12345678901234", "", "Rua", "Curitiba", "PR", "Centro",
                    "80000000", "Contato", "41999999999", ["fiscal@empresa.test", "financeiro@empresa.test"]),
                new AcceptanceApproval("Solicitante", "Responsável", "Cargo", "Setor", new DateOnly(2026, 11, 20),
                    false, ""))),
            CancellationToken.None);

        Assert.Equal(ClientDecisionOutcome.Recorded, result.Outcome);
        Assert.Null(result.Decision);
        Assert.Equal("42", submission.QuoteId);
        Assert.Equal(ClientDecisionKind.Acceptance, submission.Request?.Kind);
        Assert.NotEqual(Guid.Empty, result.Receipt?.Id);
        Assert.Equal(ClientDecisionKind.Acceptance, result.Receipt?.Kind);
        Assert.Equal(recordedAt, result.Receipt?.RecordedAt);
    }

    [Fact]
    public async Task EnvioDeAmostraNaoEDelegadoAoSpringNestaEntrega()
    {
        Submission submission = new(ClientDecisionOutcome.Recorded);
        ForwardedClientDecisionRecording recording = new(submission, TimeProvider.System);

        ClientDecisionResult result = await recording.RecordAsync(
            "42", new ForwardedClientDecisionRequest(ClientDecisionKind.SampleShipment), CancellationToken.None);

        Assert.Equal(ClientDecisionOutcome.NotAllowed, result.Outcome);
        Assert.Null(submission.QuoteId);
    }

    [Fact]
    public async Task AceiteSemTermoRetornaValidacaoAntesDeChamarOAdapter()
    {
        Submission submission = new(ClientDecisionOutcome.Recorded);
        ForwardedClientDecisionRecording recording = new(submission, TimeProvider.System);

        await Assert.ThrowsAsync<ClientDecisionRequestRejectedException>(() => recording.RecordAsync(
            "42", new ForwardedClientDecisionRequest(ClientDecisionKind.Acceptance), CancellationToken.None));

        Assert.Null(submission.QuoteId);
    }

    [Fact]
    public async Task RecusaEncaminhaJustificativaOpcionalAoSpring()
    {
        Submission submission = new(ClientDecisionOutcome.Recorded);
        ForwardedClientDecisionRecording recording = new(submission, TimeProvider.System);

        ClientDecisionResult result = await recording.RecordAsync(
            "42",
            new ForwardedClientDecisionRequest(ClientDecisionKind.Rejection, Justification: "Motivo"),
            CancellationToken.None);

        Assert.Equal(ClientDecisionOutcome.Recorded, result.Outcome);
        Assert.Equal("42", submission.QuoteId);
        Assert.Equal(ClientDecisionKind.Rejection, submission.Request?.Kind);
        Assert.Equal("Motivo", submission.Request?.Justification);
    }

    [Fact]
    public async Task JustificativaAcimaDoLimiteDoNegocioERecusadaAntesDeChamarOAdapter()
    {
        Submission submission = new(ClientDecisionOutcome.Recorded);
        ForwardedClientDecisionRecording recording = new(submission, TimeProvider.System);

        await Assert.ThrowsAsync<ClientDecisionRequestRejectedException>(() => recording.RecordAsync(
            "42",
            new ForwardedClientDecisionRequest(ClientDecisionKind.Rejection, Justification: new string('a', ClientDecisionLimits.Justification + 1)),
            CancellationToken.None));

        Assert.Null(submission.QuoteId);
    }

    private sealed class Submission(ClientDecisionOutcome outcome) : IClientDecisionSubmission
    {
        public string? QuoteId { get; private set; }
        public ForwardedClientDecisionRequest? Request { get; private set; }

        public Task<ClientDecisionOutcome> SubmitAsync(
            string quoteId, ForwardedClientDecisionRequest request, CancellationToken cancellationToken)
        {
            QuoteId = quoteId;
            Request = request;
            return Task.FromResult(outcome);
        }
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
