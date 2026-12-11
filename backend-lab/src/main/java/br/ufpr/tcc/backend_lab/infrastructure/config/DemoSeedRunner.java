package br.ufpr.tcc.backend_lab.infrastructure.config;

import java.io.IOException;
import java.time.OffsetDateTime;
import java.time.ZoneId;
import java.util.List;
import javax.sql.DataSource;

import br.ufpr.tcc.backend_lab.application.dto.request.PublicarRelatorioRequest;
import br.ufpr.tcc.backend_lab.application.dto.request.ValidarRelatorioRequest;
import br.ufpr.tcc.backend_lab.application.dto.response.RelatorioDtos;
import br.ufpr.tcc.backend_lab.application.service.GeradorDocumentoOrcamento;
import br.ufpr.tcc.backend_lab.application.service.GeradorPdfRelatorio;
import br.ufpr.tcc.backend_lab.application.service.MontadorSnapshotRelatorio;
import br.ufpr.tcc.backend_lab.application.usecase.ObterRelatorioUseCase;
import br.ufpr.tcc.backend_lab.application.usecase.PublicarRelatorioUseCase;
import br.ufpr.tcc.backend_lab.application.usecase.ValidarRelatorioUseCase;
import br.ufpr.tcc.backend_lab.domain.model.entity.DocumentoOrcamento;
import br.ufpr.tcc.backend_lab.domain.repository.DocumentoOrcamentoRepository;
import br.ufpr.tcc.backend_lab.domain.repository.OrcamentoRepository;
import br.ufpr.tcc.backend_lab.domain.repository.RelatorioTecnicoRepository;
import jakarta.persistence.EntityManager;
import org.springframework.boot.ApplicationArguments;
import org.springframework.boot.ApplicationRunner;
import org.springframework.boot.autoconfigure.condition.ConditionalOnProperty;
import org.springframework.core.io.ClassPathResource;
import org.springframework.jdbc.core.JdbcTemplate;
import org.springframework.jdbc.datasource.init.ResourceDatabasePopulator;
import org.springframework.stereotype.Component;
import org.springframework.transaction.annotation.Transactional;

@Component
@ConditionalOnProperty(name = "demo.seed.enabled", havingValue = "true")
public class DemoSeedRunner implements ApplicationRunner {
    private static final String DEMO_QUOTE_CODE = "DEMO-LACTEC-001";
    private static final String DEMO_SEED_VERSION = "development-catalog-v2";
    private static final String DEMO_EXECUTION_SEED_VERSION = "development-technical-executions-v1";
    private static final String HU25_SEED_VERSION = "hu25-ensaios-v1";
    private static final String CLIENT_PIPELINE_SEED_VERSION = "development-client-pipeline-v1";
    private static final String CLIENT_DECISION_SEED_VERSION = "development-client-decisions-v1";
    private static final String QUOTE_PROTOCOL_SEED_VERSION = "development-quote-protocol-v2";
    private static final String REPORT_SEED_VERSION = "development-reports-hu27-v2";
    private static final String EQUIPMENT_HISTORY_SEED_VERSION = "development-equipment-history-v1";
    private static final String MONITORING_QUOTE_PREFIX = "DEMO-MON-%";
    private static final String MONITORING_SAMPLE_PREFIX = "A-MON-%";
    private static final ZoneId FUSO_LABORATORIO = ZoneId.of("America/Sao_Paulo");
    private static final String CLIENT_PIPELINE_QUOTE_PREFIX = "DEMO-PIPE-2026-%";
    private static final String CLIENT_PURCHASE_ORDER_QUOTE_CODE = "DEMO-PIPE-2026-005";
    private static final String EMAIL_TECNICO_DEMO = "demo.tecnico.helena@example.test";
    private static final List<String> ETAPAS_SEM_PROPOSTA =
            List.of("Qualificação", "Em análise pela área", "Elaborando proposta");
    private static final List<String> REFERENCIAS_LAUDOS_PUBLICADOS = List.of(
            "LAUDO-DEMO-2026-005-A", "LAUDO-DEMO-2026-009-A");

    private final DataSource dataSource;
    private final JdbcTemplate jdbc;
    private final OrcamentoRepository orcamentoRepository;
    private final DocumentoOrcamentoRepository documentoOrcamentoRepository;
    private final GeradorDocumentoOrcamento geradorDocumentoOrcamento;
    private final ObterRelatorioUseCase obterRelatorio;
    private final ValidarRelatorioUseCase validarRelatorio;
    private final PublicarRelatorioUseCase publicarRelatorio;
    private final RelatorioTecnicoRepository relatorioRepository;
    private final MontadorSnapshotRelatorio snapshots;
    private final GeradorPdfRelatorio geradorPdfRelatorio;
    private final EntityManager entityManager;

    public DemoSeedRunner(
            DataSource dataSource,
            JdbcTemplate jdbc,
            OrcamentoRepository orcamentoRepository,
            DocumentoOrcamentoRepository documentoOrcamentoRepository,
            GeradorDocumentoOrcamento geradorDocumentoOrcamento,
            ObterRelatorioUseCase obterRelatorio,
            ValidarRelatorioUseCase validarRelatorio,
            PublicarRelatorioUseCase publicarRelatorio,
            RelatorioTecnicoRepository relatorioRepository,
            MontadorSnapshotRelatorio snapshots,
            GeradorPdfRelatorio geradorPdfRelatorio,
            EntityManager entityManager) {
        this.dataSource = dataSource;
        this.jdbc = jdbc;
        this.orcamentoRepository = orcamentoRepository;
        this.documentoOrcamentoRepository = documentoOrcamentoRepository;
        this.geradorDocumentoOrcamento = geradorDocumentoOrcamento;
        this.obterRelatorio = obterRelatorio;
        this.validarRelatorio = validarRelatorio;
        this.publicarRelatorio = publicarRelatorio;
        this.relatorioRepository = relatorioRepository;
        this.snapshots = snapshots;
        this.geradorPdfRelatorio = geradorPdfRelatorio;
        this.entityManager = entityManager;
    }

    @Override
    @Transactional(rollbackFor = Exception.class)
    public void run(ApplicationArguments args) throws Exception {
        jdbc.execute(
                "CREATE TABLE IF NOT EXISTS demo_seed_runs (seed_key VARCHAR(100) PRIMARY KEY)");
        if (!seedVersionExists(DEMO_SEED_VERSION)) {
            new ResourceDatabasePopulator(new ClassPathResource("database/demo-seed.sql"))
                    .execute(dataSource);
            inserirPdfDeDemonstracaoSeAusente();
            jdbc.update("INSERT INTO demo_seed_runs (seed_key) VALUES (?)", DEMO_SEED_VERSION);
        }
        if (!seedVersionExists(HU25_SEED_VERSION)) {
            new ResourceDatabasePopulator(new ClassPathResource("database/demo-seed-hu25.sql"))
                    .execute(dataSource);
            jdbc.update("INSERT INTO demo_seed_runs (seed_key) VALUES (?)", HU25_SEED_VERSION);
        }
        if (!seedVersionExists(DEMO_EXECUTION_SEED_VERSION)) {
            new ResourceDatabasePopulator(new ClassPathResource("database/demo-execution-seed.sql"))
                    .execute(dataSource);
            jdbc.update("INSERT INTO demo_seed_runs (seed_key) VALUES (?)", DEMO_EXECUTION_SEED_VERSION);
        }
        if (!seedVersionExists(CLIENT_PIPELINE_SEED_VERSION)) {
            new ResourceDatabasePopulator(
                            new ClassPathResource("database/demo-client-pipeline-seed.sql"))
                    .execute(dataSource);
            inserirPdfsDasPropostasDemonstrativas();
            jdbc.update("INSERT INTO demo_seed_runs (seed_key) VALUES (?)", CLIENT_PIPELINE_SEED_VERSION);
        }
        if (!seedVersionExists(CLIENT_DECISION_SEED_VERSION)) {
            new ResourceDatabasePopulator(
                            new ClassPathResource("database/demo-client-decision-seed.sql"))
                    .execute(dataSource);
            inserirOrdemCompraDemonstrativaSeAusente();
            jdbc.update("INSERT INTO demo_seed_runs (seed_key) VALUES (?)", CLIENT_DECISION_SEED_VERSION);
        }
        if (!seedVersionExists(QUOTE_PROTOCOL_SEED_VERSION)) {
            new ResourceDatabasePopulator(new ClassPathResource("database/demo-quote-protocol-seed.sql"))
                    .execute(dataSource);
            jdbc.update("INSERT INTO demo_seed_runs (seed_key) VALUES (?)", QUOTE_PROTOCOL_SEED_VERSION);
        }
        if (!seedVersionExists(REPORT_SEED_VERSION)) {
            new ResourceDatabasePopulator(new ClassPathResource("database/demo-report-seed.sql"))
                    .execute(dataSource);
            publicarLaudosDemonstrativos();
            jdbc.update("INSERT INTO demo_seed_runs (seed_key) VALUES (?)", REPORT_SEED_VERSION);
        }
        if (!seedVersionExists(EQUIPMENT_HISTORY_SEED_VERSION)) {
            new ResourceDatabasePopulator(
                            new ClassPathResource("database/demo-equipment-history-seed.sql"))
                    .execute(dataSource);
            gerarPdfsDasPropostas(jdbc.query(
                    "SELECT id FROM orcamentos WHERE code LIKE ? ORDER BY code",
                    (resultSet, rowNum) -> resultSet.getLong("id"),
                    MONITORING_QUOTE_PREFIX));
            liberarContextoPersistencia();
            publicarHistoricoDosEquipamentos();
            jdbc.update("INSERT INTO demo_seed_runs (seed_key) VALUES (?)", EQUIPMENT_HISTORY_SEED_VERSION);
        }
    }

    /**
     * Valida e publica os laudos do histórico dos equipamentos pelos casos de uso e depois
     * leva as datas do relatório para a campanha de cada ensaio. Sem isso todos os laudos
     * teriam a data da carga e as séries do portal mostrariam um único ponto no tempo.
     */
    private void publicarHistoricoDosEquipamentos() {
        record Pendente(long relatorioId, long tecnicoId, OffsetDateTime publicadoEm) { }

        List<Pendente> pendentes = jdbc.query(
                "SELECT r.id, e.responsavel_id, e.published_at FROM relatorios_tecnicos r "
                        + "JOIN execucoes_ensaios e ON e.id = r.execucao_id "
                        + "JOIN amostras a ON a.id = e.amostra_id "
                        + "WHERE a.codigo LIKE ? AND e.status = 'report-published' "
                        + "AND e.published_at IS NOT NULL "
                        + "AND r.validation_status = 'PENDING_VALIDATION' AND r.published = FALSE "
                        + "ORDER BY e.published_at, r.id",
                (resultSet, rowNum) -> new Pendente(
                        resultSet.getLong(1),
                        resultSet.getLong(2),
                        resultSet.getObject(3, OffsetDateTime.class)),
                MONITORING_SAMPLE_PREFIX);

        for (Pendente pendente : pendentes) {
            String id = Long.toString(pendente.relatorioId());
            var detalhe = obterRelatorio.executar(id);
            var validacao = validarRelatorio.executar(id,
                    new ValidarRelatorioRequest(detalhe.version(), detalhe.contentFingerprint()),
                    pendente.tecnicoId());
            publicarRelatorio.executar(id, new PublicarRelatorioRequest(validacao.version()),
                    pendente.tecnicoId());

            OffsetDateTime publicadoEm = pendente.publicadoEm()
                    .atZoneSameInstant(FUSO_LABORATORIO).toOffsetDateTime();
            OffsetDateTime validadoEm = publicadoEm.minusHours(3);
            jdbc.update(
                    "UPDATE relatorios_tecnicos SET created_at = ?, validated_at = ?, published_at = ? "
                            + "WHERE id = ?",
                    publicadoEm.minusDays(2), validadoEm, publicadoEm, pendente.relatorioId());
            regerarPdfValidado(pendente.relatorioId(), pendente.tecnicoId(), validadoEm);
            liberarContextoPersistencia();
        }
    }

    /**
     * Grava o que está pendente e esvazia o contexto de persistência. Cada publicação recarrega
     * o orçamento com lock; com várias publicações do mesmo orçamento numa só transação, a
     * entidade já carregada faz o refresh do Hibernate falhar.
     */
    private void liberarContextoPersistencia() {
        entityManager.flush();
        entityManager.clear();
    }

    /** O PDF validado traz a data de validação; ele é refeito com a data da campanha. */
    private void regerarPdfValidado(long relatorioId, long tecnicoId, OffsetDateTime validadoEm) {
        var relatorio = relatorioRepository.findById(relatorioId)
                .orElseThrow(() -> new IllegalStateException(
                        "Relatório de demonstração não encontrado: " + relatorioId));
        RelatorioDtos.PessoaRef validador = jdbc.queryForObject(
                "SELECT nome, unidade FROM usuarios WHERE id = ?",
                (resultSet, rowNum) -> new RelatorioDtos.PessoaRef(
                        Long.toString(tecnicoId), resultSet.getString("nome"), resultSet.getString("unidade")),
                tecnicoId);
        byte[] pdf = geradorPdfRelatorio.gerarValidado(Long.toString(relatorioId),
                snapshots.conteudo(relatorio), validadoEm, validador);
        jdbc.update("UPDATE documentos_relatorios SET content = ? WHERE relatorio_id = ?",
                pdf, relatorioId);
    }

    private void publicarLaudosDemonstrativos() {
        Long tecnicoId = jdbc.queryForObject(
                "SELECT id FROM usuarios WHERE email_normalizado = ? AND perfil = ?",
                Long.class, EMAIL_TECNICO_DEMO, "TECNICO");
        if (tecnicoId == null) {
            throw new IllegalStateException("Técnico de demonstração não encontrado");
        }

        List<Long> relatorioIds = jdbc.query(
                "SELECT r.id FROM relatorios_tecnicos r "
                        + "JOIN execucoes_ensaios e ON e.id = r.execucao_id "
                        + "WHERE e.status = 'report-published' AND e.report_reference IN (?, ?) "
                        + "AND r.validation_status = 'PENDING_VALIDATION' AND r.published = FALSE "
                        + "ORDER BY r.id",
                (resultSet, rowNum) -> resultSet.getLong("id"),
                REFERENCIAS_LAUDOS_PUBLICADOS.get(0), REFERENCIAS_LAUDOS_PUBLICADOS.get(1));

        for (Long relatorioId : relatorioIds) {
            String id = relatorioId.toString();
            var detalhe = obterRelatorio.executar(id);
            var validacao = validarRelatorio.executar(id,
                    new ValidarRelatorioRequest(detalhe.version(), detalhe.contentFingerprint()), tecnicoId);
            publicarRelatorio.executar(id, new PublicarRelatorioRequest(validacao.version()), tecnicoId);
        }
    }

    private void inserirPdfsDasPropostasDemonstrativas() {
        List<Long> quoteIds =
                jdbc.query(
                        "SELECT id FROM orcamentos WHERE code LIKE ? AND stage NOT IN (?, ?, ?) ORDER BY code",
                        (resultSet, rowNum) -> resultSet.getLong("id"),
                        CLIENT_PIPELINE_QUOTE_PREFIX,
                        ETAPAS_SEM_PROPOSTA.get(0),
                        ETAPAS_SEM_PROPOSTA.get(1),
                        ETAPAS_SEM_PROPOSTA.get(2));

        gerarPdfsDasPropostas(quoteIds);
    }

    private void gerarPdfsDasPropostas(List<Long> quoteIds) {
        for (Long quoteId : quoteIds) {
            if (documentoOrcamentoRepository.existsById(quoteId)) {
                continue;
            }
            var orcamento =
                    orcamentoRepository
                            .buscarDetalhePorId(quoteId)
                            .orElseThrow(() -> new IllegalStateException(
                                    "Orçamento de demonstração não encontrado: " + quoteId));
            var documento = new DocumentoOrcamento();
            documento.setOrcamento(orcamento);
            documento.setContent(geradorDocumentoOrcamento.gerar(orcamento));
            documentoOrcamentoRepository.save(documento);
        }
    }

    private void inserirPdfDeDemonstracaoSeAusente() throws Exception {
        List<Long> quoteIds =
                jdbc.query(
                        "SELECT id FROM orcamentos WHERE code = ?",
                        (resultSet, rowNum) -> resultSet.getLong("id"),
                        DEMO_QUOTE_CODE);
        if (!quoteIds.isEmpty()) {
            Long quoteId = quoteIds.get(0);
            Integer documentCount =
                    jdbc.queryForObject(
                            "SELECT COUNT(*) FROM documentos_orcamentos WHERE orcamento_id = ?",
                            Integer.class,
                            quoteId);
            if (documentCount != null && documentCount == 0) {
                byte[] pdf =
                        new ClassPathResource("database/demo-quote-lactec.pdf")
                                .getContentAsByteArray();
                jdbc.update(
                        "INSERT INTO documentos_orcamentos (orcamento_id, content) VALUES (?, ?)",
                        quoteId,
                        pdf);
            }
        }
    }

    private void inserirOrdemCompraDemonstrativaSeAusente() throws IOException {
        List<Long> aceiteIds = jdbc.query(
                "SELECT a.orcamento_id FROM aceites_orcamentos a "
                        + "JOIN orcamentos o ON o.id = a.orcamento_id "
                        + "WHERE o.code = ? AND a.method = 'ORDEM_DE_COMPRA'",
                (resultSet, rowNum) -> resultSet.getLong("orcamento_id"),
                CLIENT_PURCHASE_ORDER_QUOTE_CODE);
        if (aceiteIds.isEmpty()) {
            return;
        }

        Long aceiteId = aceiteIds.get(0);
        Integer quantidade = jdbc.queryForObject(
                "SELECT COUNT(*) FROM ordens_compra_orcamentos WHERE aceite_id = ?",
                Integer.class,
                aceiteId);
        if (quantidade != null && quantidade == 0) {
            byte[] pdf = new ClassPathResource("database/demo-purchase-order.pdf")
                    .getContentAsByteArray();
            jdbc.update(
                    "INSERT INTO ordens_compra_orcamentos (aceite_id, file_name, content_type, content) "
                            + "VALUES (?, ?, ?, ?)",
                    aceiteId,
                    "ordem-compra-demo-2026-005.pdf",
                    "application/pdf",
                    pdf);
        }
    }

    private boolean seedVersionExists(String version) {
        Integer count =
                jdbc.queryForObject(
                        "SELECT COUNT(*) FROM demo_seed_runs WHERE seed_key = ?",
                        Integer.class,
                        version);
        return count != null && count > 0;
    }
}
