package br.ufpr.tcc.auth.authentication;

import java.time.Duration;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;
import org.springframework.beans.factory.annotation.Value;
import org.springframework.scheduling.annotation.Scheduled;
import org.springframework.stereotype.Component;

/**
 * Tarefa periodica que apaga contadores de tentativa de login antigos e ja resolvidos.
 *
 * O contador existe para sustentar a regra das cinco tentativas, e nao para guardar
 * historico: quem guarda historico e a trilha de auditoria, que vive noutro lugar e tem
 * prazo proprio. Sem esta tarefa a tabela so cresce, porque o acerto de senha zera o contador
 * mas nao apaga a linha, e cada identificador ja apresentado deixa uma linha para sempre,
 * inclusive endereco que nunca foi cliente. Quem decide quantos identificadores distintos
 * aparecem e quem tenta entrar, e nao o cadastro, entao o crescimento nao tem teto natural.
 *
 * Com mais de uma instancia publicada a tarefa roda em todas elas, e isso e aceitavel aqui:
 * apagar linha que outra instancia ja removeu nao afeta linha nenhuma, entao a repeticao
 * custa uma consulta e nao gera conflito nem perda.
 */
@Component
public class LoginAttemptPurge {

    private static final Logger LOGGER = LoggerFactory.getLogger(LoginAttemptPurge.class);

    private final LoginAttemptLedger ledger;
    private final Duration retention;

    LoginAttemptPurge(LoginAttemptLedger ledger,
            @Value("${auth.login-attempt.retention}") Duration retention) {
        this.ledger = ledger;
        this.retention = retention;
    }

    /**
     * Executa o expurgo no horario configurado e registra quantas linhas sairam.
     *
     * Nenhum identificador vai para o log, nem resumido. O que serve a quem opera e o tamanho
     * do que saiu, e o identificador nao e legivel nem no banco, entao publica lo no log
     * desfaria exatamente a protecao que a tabela tem.
     */
    @Scheduled(cron = "${auth.login-attempt.purge-cron}", zone = "${auth.login-attempt.purge-zone}")
    public void purge() {
        int removed = ledger.purgeSettled(retention);
        LOGGER.info("Expurgo de contadores de tentativa de login removeu {} linhas", removed);
    }
}
