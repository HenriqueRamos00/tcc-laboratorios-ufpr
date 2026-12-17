package br.ufpr.tcc.auth.authentication;

import static org.assertj.core.api.Assertions.assertThat;

import br.ufpr.tcc.auth.shared.database.OracleIntegrationTestBase;
import java.time.Duration;
import java.util.UUID;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;

/**
 * Prova o expurgo do contador de tentativa de login contra um Oracle de verdade.
 *
 * Sem banco real nao da para provar nada disto, porque o corte de tempo e o recorte do
 * bloqueio acontecem dentro do proprio comando, pelo relogio do banco.
 *
 * O caso que mais importa e o do contador bloqueado. Um expurgo que apague a linha de quem
 * esta trancado destranca a conta, e entrega cinco tentativas novas justamente a quem estiver
 * atacando aquela conta no instante do expurgo.
 */
class LoginAttemptPurgeIntegrationTest extends OracleIntegrationTestBase {

    private static final long APPLICATION = 1L;

    private static final Duration COOLDOWN = Duration.ofMinutes(15);

    private static final int FAILURES_THAT_LOCK = 5;

    /**
     * Prazo zero, que vence no instante em que o comando roda.
     *
     * Com prazo zero o corte cai no proprio SYSTIMESTAMP, e a linha gravada um instante antes
     * ja esta do lado de fora dele. Assim o valor-limite fica exato, sem relogio de parede e
     * sem o teste adiantar coluna por fora, que seria reimplementar o que a producao faz.
     */
    private static final Duration ALREADY_SETTLED = Duration.ZERO;

    @Autowired
    private LoginAttemptLedger ledger;

    private String uniqueIdentifier() {
        return UUID.randomUUID() + "@exemplo.com";
    }

    private void lockAccount(String identifier) {
        for (int attempt = 1; attempt <= FAILURES_THAT_LOCK; attempt++) {
            ledger.registerFailure(APPLICATION, identifier, COOLDOWN);
        }
    }

    @Test
    @DisplayName("o expurgo nao destranca conta bloqueada")
    void purgeKeepsLockedCounter() {
        String identifier = uniqueIdentifier();
        lockAccount(identifier);
        assertThat(ledger.currentOutcome(APPLICATION, identifier).locked()).isTrue();

        ledger.purgeSettled(ALREADY_SETTLED);

        assertThat(ledger.currentOutcome(APPLICATION, identifier).locked()).isTrue();
    }

    @Test
    @DisplayName("o expurgo remove o contador ja resolvido")
    void purgeRemovesSettledCounter() {
        ledger.purgeSettled(ALREADY_SETTLED);

        String identifier = uniqueIdentifier();
        ledger.registerFailure(APPLICATION, identifier, COOLDOWN);
        ledger.registerSuccess(APPLICATION, identifier);

        assertThat(ledger.purgeSettled(ALREADY_SETTLED)).isEqualTo(1);
    }

    @Test
    @DisplayName("o expurgo respeita o prazo e poupa contador recente")
    void purgeKeepsCounterInsideRetention() {
        String identifier = uniqueIdentifier();
        ledger.registerFailure(APPLICATION, identifier, COOLDOWN);
        ledger.registerSuccess(APPLICATION, identifier);

        assertThat(ledger.purgeSettled(Duration.ofDays(30))).isZero();
    }
}
