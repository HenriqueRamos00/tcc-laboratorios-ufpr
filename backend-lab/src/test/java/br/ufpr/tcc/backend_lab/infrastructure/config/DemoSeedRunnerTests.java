package br.ufpr.tcc.backend_lab.infrastructure.config;

import static org.junit.jupiter.api.Assertions.assertArrayEquals;
import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertThrows;
import static org.junit.jupiter.api.Assertions.assertTrue;

import java.math.BigDecimal;
import java.nio.charset.StandardCharsets;
import java.util.List;

import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.DefaultApplicationArguments;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.jdbc.core.JdbcTemplate;
import org.springframework.security.crypto.password.PasswordEncoder;

@SpringBootTest(
        properties = {
            "demo.seed.enabled=true",
            "spring.datasource.url=jdbc:h2:mem:demo_seed_idempotency;MODE=PostgreSQL;DB_CLOSE_DELAY=-1",
            "spring.jpa.hibernate.ddl-auto=create-drop"
        })
class DemoSeedRunnerTests {
    private static final String EMAIL_CLIENTE_DEMO = "demo.cliente.mariana@example.test";
    private static final String EMAIL_LACTEC = "lactec@lactec.com";
    private static final String CNPJ_EMPRESA_DEMO = "98765432000198";
    private static final String CODIGO_ORCAMENTO_DEMO = "DEMO-SEED-2026-001";
    private static final String CODIGO_ORCAMENTO_REMOVIDO = "DEMO-SEED-2026-002";
    private static final String CODIGO_ORCAMENTO_LACTEC = "DEMO-LACTEC-001";

    @Autowired private DemoSeedRunner runner;
    @Autowired private JdbcTemplate jdbc;
    @Autowired private PasswordEncoder passwordEncoder;

    @Test
    @DisplayName("preserva alterações e não marca uma carga incompleta como concluída")
    void preservaAlteracoesEPermiteTentarNovamenteAposFalha() throws Exception {
        assertEquals(6, contar("empresas"));
        assertEquals(13, contar("usuarios"));
        assertEquals(7, contar("clientes"));
        assertEquals(49, contar("orcamentos"));
        assertEquals(73, contar("itens_orcamento"));
        assertEquals(10, contar("cliente_empresas"));
        assertEquals(21, contar("documentos_orcamentos"));
        assertEquals(8, contar("demo_seed_runs"));
        assertEquals(0, jdbc.queryForObject(
                "SELECT COUNT(*) FROM orcamentos WHERE protocol IS NULL AND ("
                        + "code LIKE 'DEMO-SEED-2026-%' OR code LIKE 'DEMO-PIPE-2026-%' "
                        + "OR code = 'DEMO-LACTEC-001')",
                Integer.class));
        assertEquals(0, jdbc.queryForObject(
                "SELECT COUNT(*) FROM (SELECT protocol FROM orcamentos WHERE "
                        + "code LIKE 'DEMO-SEED-2026-%' OR code LIKE 'DEMO-PIPE-2026-%' "
                        + "OR code = 'DEMO-LACTEC-001' GROUP BY protocol HAVING COUNT(*) > 1) duplicados",
                Integer.class));
        assertEquals(30, contar("relatorios_tecnicos"));
        assertEquals(27, jdbc.queryForObject(
                "SELECT COUNT(*) FROM relatorios_tecnicos WHERE published = TRUE "
                        + "AND validation_status = 'VALIDATED' AND validated_by_id IS NOT NULL",
                Integer.class));
        assertEquals(0, jdbc.queryForObject(
                "SELECT COUNT(*) FROM relatorios_tecnicos r "
                        + "WHERE r.published = TRUE AND (r.validated_snapshot IS NULL "
                        + "OR r.validated_snapshot NOT LIKE '%L-DEMO-20%')",
                Integer.class));
        assertEquals(27, contar("documentos_relatorios"));
        assertEquals(27, jdbc.queryForObject(
                "SELECT COUNT(*) FROM documentos_relatorios WHERE pdf_valido = TRUE",
                Integer.class));
        assertEquals(2, jdbc.queryForObject(
                "SELECT COUNT(*) FROM relatorios_tecnicos r "
                        + "JOIN execucoes_ensaios e ON e.id = r.execucao_id "
                        + "JOIN documentos_relatorios d ON d.relatorio_id = r.id "
                        + "WHERE e.report_reference IN ('LAUDO-DEMO-2026-005-A', 'LAUDO-DEMO-2026-009-A') "
                        + "AND e.status = 'report-published' AND r.validation_status = 'VALIDATED' "
                        + "AND r.published = TRUE AND r.validated_quote_id = e.orcamento_id "
                        + "AND r.validated_company_id = (SELECT o.empresa_id FROM orcamentos o "
                        + "WHERE o.id = e.orcamento_id) AND r.validated_sample_id = e.amostra_id "
                        + "AND r.validated_by_id IS NOT NULL AND r.published_by_id IS NOT NULL "
                        + "AND d.pdf_valido = TRUE",
                Integer.class));
        List<byte[]> documentosRelatorios = jdbc.query(
                "SELECT d.content FROM documentos_relatorios d",
                (resultSet, rowNum) -> resultSet.getBytes("content"));
        assertTrue(documentosRelatorios.stream().allMatch(pdf ->
                new String(pdf, 0, 5, StandardCharsets.US_ASCII).equals("%PDF-")));
        assertEquals(
                List.of("DEMO-RT-UMB-01:4", "DEMO-TR-AUX-02:4", "DEMO-TR-CIC-01:6",
                        "DEMO-TR-ELV-01:5", "DEMO-TR-PIN-02:6"),
                jdbc.query(
                        "SELECT eq.tag, COUNT(r.id) AS total FROM equipamentos eq "
                                + "JOIN relatorios_tecnicos r ON r.validated_equipment_id = eq.id "
                                + "AND r.published = TRUE AND r.validation_status = 'VALIDATED' "
                                + "WHERE eq.tag LIKE 'DEMO-%' AND eq.tag <> 'DEMO-TR-HU25-01' "
                                + "GROUP BY eq.tag ORDER BY eq.tag",
                        (resultSet, rowNum) -> resultSet.getString("tag") + ":" + resultSet.getInt("total")));
        // Os laudos do histórico ficam com a data da campanha, e não com a data da carga.
        assertEquals(0, jdbc.queryForObject(
                "SELECT COUNT(*) FROM relatorios_tecnicos r "
                        + "JOIN execucoes_ensaios e ON e.id = r.execucao_id "
                        + "JOIN amostras a ON a.id = e.amostra_id "
                        + "WHERE a.codigo LIKE 'A-MON-%' AND (r.published_at IS NULL "
                        + "OR r.published_at <> e.published_at OR r.validated_at >= r.published_at)",
                Integer.class));
        assertEquals(25, jdbc.queryForObject(
                "SELECT COUNT(DISTINCT r.published_at) FROM relatorios_tecnicos r "
                        + "JOIN execucoes_ensaios e ON e.id = r.execucao_id "
                        + "JOIN amostras a ON a.id = e.amostra_id WHERE a.codigo LIKE 'A-MON-%'",
                Integer.class));
        // Os totalizadores publicados fecham com a soma dos gases, como o portal confere.
        assertEquals(0, jdbc.queryForObject(
                "SELECT COUNT(*) FROM medicoes_ensaios t "
                        + "JOIN execucoes_ensaios e ON e.id = t.execucao_id "
                        + "JOIN amostras a ON a.id = e.amostra_id "
                        + "WHERE a.codigo LIKE 'A-MON-%' AND t.codigo IN ('combustible-gases', 'total-gases') "
                        + "AND t.quantidade <> (SELECT COALESCE(SUM(g.quantidade), 0) FROM medicoes_ensaios g "
                        + "WHERE g.execucao_id = t.execucao_id AND g.tipo_resultado = 'quantity' "
                        + "AND (g.codigo IN ('h2', 'ch4', 'co', 'c2h4', 'c2h6', 'c2h2') "
                        + "OR (t.codigo = 'total-gases' AND g.codigo IN ('o2', 'n2', 'co2'))))",
                Integer.class));
        assertEquals(0, jdbc.queryForObject(
                "SELECT COUNT(*) FROM execucoes_ensaios e JOIN amostras a ON a.id = e.amostra_id "
                        + "WHERE a.codigo LIKE 'A-MON-%' AND e.codigo NOT LIKE 'E-%/20%'",
                Integer.class));
        // Os físico-químicos têm três instrumentos; o snapshot validado não pode repetir medições,
        // senão o portal recusa a análise ao montar os indicadores.
        assertEquals(11, jdbc.queryForObject(
                "SELECT COUNT(*) FROM relatorios_tecnicos r "
                        + "JOIN execucoes_ensaios e ON e.id = r.execucao_id "
                        + "JOIN amostras a ON a.id = e.amostra_id "
                        + "WHERE a.codigo LIKE 'A-MON-%' AND e.tipo_analise = 'physical-chemical' "
                        + "AND (SELECT COUNT(*) FROM execucoes_instrumentos x WHERE x.execucao_id = e.id) = 3 "
                        + "AND LENGTH(r.validated_snapshot) - LENGTH(REPLACE(r.validated_snapshot, "
                        + "'\"dielectric-strength\"', '')) = LENGTH('\"dielectric-strength\"')",
                Integer.class));
        assertEquals(35, contar("amostras"));
        assertEquals(5, contar("instrumentos_laboratoriais"));
        assertEquals(48, contar("execucoes_ensaios"));
        assertEquals(238, contar("medicoes_ensaios"));
        assertEquals(
                0,
                jdbc.queryForObject(
                        "SELECT COUNT(*) FROM execucoes_ensaios e "
                                + "JOIN orcamentos o ON o.id = e.orcamento_id "
                                + "WHERE o.status NOT IN ('InProgress', 'Finished')",
                        Integer.class));
        assertEquals(
                0,
                jdbc.queryForObject(
                        "SELECT COUNT(*) FROM orcamentos o "
                                + "WHERE o.code LIKE 'DEMO-SEED-2026-%' "
                                + "AND o.stage IN ('Em execução', 'Completo', 'Validado', 'Finalizado', "
                                + "'Elaborando relatório', 'Relatório publicado') "
                                + "AND NOT EXISTS (SELECT 1 FROM execucoes_ensaios e "
                                + "WHERE e.orcamento_id = o.id)",
                        Integer.class));
        assertEquals(
                1,
                jdbc.queryForObject(
                        "SELECT COUNT(*) FROM orcamentos o "
                                + "WHERE o.code = 'DEMO-PIPE-2026-005' "
                                + "AND o.status = 'InProgress' AND o.stage = 'Aprovado pelo cliente' "
                                + "AND NOT EXISTS (SELECT 1 FROM execucoes_ensaios e "
                                + "WHERE e.orcamento_id = o.id)",
                        Integer.class));
        assertEquals(
                15,
                jdbc.queryForObject(
                        "SELECT COUNT(DISTINCT stage) FROM orcamentos WHERE code LIKE 'DEMO-PIPE-2026-%'",
                        Integer.class));
        // Toda execução marcada como publicada tem um relatório técnico publicado de verdade.
        assertEquals(
                0,
                jdbc.queryForObject(
                        "SELECT COUNT(*) FROM execucoes_ensaios e "
                                + "WHERE e.status = 'report-published' AND NOT EXISTS ("
                                + "SELECT 1 FROM relatorios_tecnicos r "
                                + "WHERE r.execucao_id = e.id AND r.published = TRUE)",
                        Integer.class));
        assertEquals(
                0,
                jdbc.queryForObject(
                        "SELECT COUNT(*) FROM orcamentos o "
                                + "WHERE o.code LIKE 'DEMO-PIPE-2026-%' "
                                + "AND o.total_price <> (SELECT SUM(i.sample_count * i.unit_price) "
                                + "FROM itens_orcamento i WHERE i.orcamento_id = o.id)",
                        Integer.class));
        List<byte[]> documentosPipeline =
                jdbc.query(
                        "SELECT d.content FROM documentos_orcamentos d "
                                + "JOIN orcamentos o ON o.id = d.orcamento_id "
                                + "WHERE o.code LIKE 'DEMO-PIPE-2026-%'",
                        (resultSet, rowNum) -> resultSet.getBytes("content"));
        assertEquals(13, documentosPipeline.size());
        assertTrue(
                documentosPipeline.stream()
                        .allMatch(pdf -> new String(pdf, 0, 5, StandardCharsets.US_ASCII).equals("%PDF-")));
        assertEquals(
                10,
                jdbc.queryForObject(
                        "SELECT COUNT(*) FROM aceites_orcamentos a "
                                + "JOIN orcamentos o ON o.id = a.orcamento_id "
                                + "WHERE o.code LIKE 'DEMO-PIPE-2026-%'",
                        Integer.class));
        assertEquals(
                0,
                jdbc.queryForObject(
                        "SELECT COUNT(*) FROM orcamentos o "
                                + "WHERE o.code LIKE 'DEMO-PIPE-2026-%' "
                                + "AND o.stage IN ('Aprovado pelo cliente', 'Aguardando entrega da amostra', "
                                + "'Recebido', 'Protocolado', 'Em execução', 'Completo', 'Validado', "
                                + "'Finalizado', 'Elaborando relatório', 'Relatório publicado') "
                                + "AND NOT EXISTS (SELECT 1 FROM aceites_orcamentos a "
                                + "WHERE a.orcamento_id = o.id)",
                        Integer.class));
        assertEquals(
                0,
                jdbc.queryForObject(
                        "SELECT COUNT(*) FROM aceites_orcamentos a "
                                + "JOIN orcamentos o ON o.id = a.orcamento_id "
                                + "WHERE o.code LIKE 'DEMO-PIPE-2026-%' AND ("
                                + "(a.method = 'TERMO_DE_ACEITE' AND NOT EXISTS "
                                + "(SELECT 1 FROM termos_aceite_orcamentos termo WHERE termo.aceite_id = a.orcamento_id)) "
                                + "OR (a.method = 'ORDEM_DE_COMPRA' AND NOT EXISTS "
                                + "(SELECT 1 FROM ordens_compra_orcamentos arquivo WHERE arquivo.aceite_id = a.orcamento_id)))",
                        Integer.class));
        assertEquals(
                9,
                jdbc.queryForObject(
                        "SELECT COUNT(*) FROM termos_aceite_orcamentos termo "
                                + "JOIN aceites_orcamentos a ON a.orcamento_id = termo.aceite_id "
                                + "JOIN orcamentos o ON o.id = a.orcamento_id "
                                + "WHERE o.code LIKE 'DEMO-PIPE-2026-%'",
                        Integer.class));
        assertEquals(
                1,
                jdbc.queryForObject(
                        "SELECT COUNT(*) FROM ordens_compra_orcamentos arquivo "
                                + "JOIN aceites_orcamentos a ON a.orcamento_id = arquivo.aceite_id "
                                + "JOIN orcamentos o ON o.id = a.orcamento_id "
                                + "WHERE o.code LIKE 'DEMO-PIPE-2026-%'",
                        Integer.class));
        byte[] ordemCompra = jdbc.queryForObject(
                "SELECT arquivo.content FROM ordens_compra_orcamentos arquivo "
                        + "JOIN aceites_orcamentos aceite ON aceite.orcamento_id = arquivo.aceite_id "
                        + "JOIN orcamentos o ON o.id = aceite.orcamento_id "
                        + "WHERE o.code = 'DEMO-PIPE-2026-005'",
                byte[].class);
        assertEquals("%PDF-", new String(ordemCompra, 0, 5, StandardCharsets.US_ASCII));
        assertEquals(4, jdbc.queryForObject("SELECT COUNT(DISTINCT tipo_resultado) FROM medicoes_ensaios", Integer.class));
        assertEquals(1, jdbc.queryForObject("SELECT COUNT(*) FROM equipamentos WHERE tag='DEMO-TR-HU25-01' AND numero_serie='111.594/1'", Integer.class));
        assertEquals(2, jdbc.queryForObject("SELECT COUNT(*) FROM execucoes_ensaios e JOIN amostras a ON a.id=e.amostra_id WHERE a.codigo='A-HU25-DEMO-001/2026'", Integer.class));
        assertTrue(
                passwordEncoder.matches(
                        "Demo@12345",
                        buscarTexto(
                                "usuarios",
                                "senha_hash",
                                "email_normalizado",
                                "demo.tecnico.helena@example.test")));
        assertTrue(
                passwordEncoder.matches(
                        "Demo@12345",
                        buscarTexto("usuarios", "senha_hash", "email_normalizado", EMAIL_CLIENTE_DEMO)));
        assertEquals(
                5,
                jdbc.queryForObject(
                        "SELECT COUNT(DISTINCT status) FROM orcamentos "
                                + "WHERE code LIKE 'DEMO-SEED-2026-%' AND status IN "
                                + "('PendingAcceptance', 'InProgress', 'Finished', 'Refused', 'Cancelled')",
                        Integer.class));
        assertEquals(
                0,
                jdbc.queryForObject(
                        "SELECT COUNT(*) FROM orcamentos o "
                                + "WHERE o.code LIKE 'DEMO-SEED-2026-%' "
                                + "AND o.code NOT IN ('DEMO-SEED-2026-021', 'DEMO-SEED-2026-022', 'DEMO-SEED-2026-023') "
                                + "AND o.total_price <> (SELECT SUM(i.sample_count * i.unit_price) "
                                + "FROM itens_orcamento i WHERE i.orcamento_id = o.id)",
                        Integer.class));

        String senhaAtualizada = "Senha atualizada no cadastro";
        String hashSenhaAtualizada = passwordEncoder.encode(senhaAtualizada);
        jdbc.update(
                "UPDATE usuarios SET nome = ?, senha_hash = ?, ativo = FALSE WHERE email_normalizado = ?",
                "Lactec editado",
                hashSenhaAtualizada,
                EMAIL_LACTEC);
        jdbc.update(
                "UPDATE usuarios SET nome = ?, senha_hash = ?, ativo = FALSE WHERE email_normalizado = ?",
                "Cliente demo editado",
                passwordEncoder.encode("Outra senha demo"),
                EMAIL_CLIENTE_DEMO);
        jdbc.update(
                "UPDATE empresas SET legal_name = ?, ativo = FALSE WHERE cnpj = ?",
                "Empresa demo editada",
                CNPJ_EMPRESA_DEMO);
        jdbc.update(
                "UPDATE orcamentos SET name = ?, status = ?, external_contact_email = ? WHERE code = ?",
                "Orçamento editado",
                "Refused",
                "contato-atualizado@example.test",
                CODIGO_ORCAMENTO_DEMO);
        jdbc.update(
                "UPDATE itens_orcamento SET test_type = ?, unit_price = ?, sample_count = 1 "
                        + "WHERE orcamento_id = (SELECT id FROM orcamentos WHERE code = ?) AND position = 1",
                "Item editado",
                new BigDecimal("777.77"),
                CODIGO_ORCAMENTO_DEMO);
        byte[] pdfAtualizado = {37, 80, 68, 70, 45, 99, 117, 115, 116, 111, 109};
        jdbc.update(
                "UPDATE documentos_orcamentos SET content = ? "
                        + "WHERE orcamento_id = (SELECT id FROM orcamentos WHERE code = ?)",
                pdfAtualizado,
                CODIGO_ORCAMENTO_LACTEC);

        runner.run(new DefaultApplicationArguments(new String[0]));

        assertEquals("Lactec editado", buscarTexto("usuarios", "nome", "email_normalizado", EMAIL_LACTEC));
        assertEquals(false, buscarBoolean("usuarios", "ativo", "email_normalizado", EMAIL_LACTEC));
        assertTrue(
                passwordEncoder.matches(
                        senhaAtualizada,
                        buscarTexto("usuarios", "senha_hash", "email_normalizado", EMAIL_LACTEC)));
        assertEquals("Cliente demo editado", buscarTexto("usuarios", "nome", "email_normalizado", EMAIL_CLIENTE_DEMO));
        assertEquals(false, buscarBoolean("usuarios", "ativo", "email_normalizado", EMAIL_CLIENTE_DEMO));
        assertEquals("Empresa demo editada", buscarTexto("empresas", "legal_name", "cnpj", CNPJ_EMPRESA_DEMO));
        assertEquals(false, buscarBoolean("empresas", "ativo", "cnpj", CNPJ_EMPRESA_DEMO));
        assertEquals("Orçamento editado", buscarTexto("orcamentos", "name", "code", CODIGO_ORCAMENTO_DEMO));
        assertEquals("Refused", buscarTexto("orcamentos", "status", "code", CODIGO_ORCAMENTO_DEMO));
        assertEquals(
                "Item editado",
                jdbc.queryForObject(
                        "SELECT test_type FROM itens_orcamento "
                                + "WHERE orcamento_id = (SELECT id FROM orcamentos WHERE code = ?) AND position = 1",
                        String.class,
                        CODIGO_ORCAMENTO_DEMO));
        assertArrayEquals(
                pdfAtualizado,
                jdbc.queryForObject(
                        "SELECT content FROM documentos_orcamentos "
                                + "WHERE orcamento_id = (SELECT id FROM orcamentos WHERE code = ?)",
                        byte[].class,
                        CODIGO_ORCAMENTO_LACTEC));
        assertEquals(49, contar("orcamentos"));
        assertEquals(73, contar("itens_orcamento"));

        long quoteId =
                jdbc.queryForObject(
                        "SELECT id FROM orcamentos WHERE code = ?",
                        Long.class,
                        CODIGO_ORCAMENTO_REMOVIDO);
        long clienteId =
                jdbc.queryForObject(
                        "SELECT c.id FROM clientes c JOIN usuarios u ON u.id = c.usuario_id "
                                + "WHERE u.email_normalizado = ?",
                        Long.class,
                        EMAIL_CLIENTE_DEMO);
        long empresaId =
                jdbc.queryForObject(
                        "SELECT id FROM empresas WHERE cnpj = ?",
                        Long.class,
                        "87654321000198");
        jdbc.update(
                "DELETE FROM cliente_empresas WHERE cliente_id = ? AND empresa_id = ?",
                clienteId,
                empresaId);
        jdbc.update("DELETE FROM itens_orcamento WHERE orcamento_id = ?", quoteId);
        jdbc.update("DELETE FROM execucoes_ensaios WHERE orcamento_id = ?", quoteId);
        jdbc.update("DELETE FROM amostras WHERE orcamento_id = ?", quoteId);
        jdbc.update("DELETE FROM orcamentos WHERE id = ?", quoteId);

        runner.run(new DefaultApplicationArguments(new String[0]));

        assertEquals(48, contar("orcamentos"));
        assertEquals(71, contar("itens_orcamento"));
        assertEquals(9, contar("cliente_empresas"));
        assertEquals(
                0,
                jdbc.queryForObject(
                        "SELECT COUNT(*) FROM orcamentos WHERE code = ?",
                        Integer.class,
                        CODIGO_ORCAMENTO_REMOVIDO));
        assertEquals(
                0,
                jdbc.queryForObject(
                        "SELECT COUNT(*) FROM cliente_empresas WHERE cliente_id = ? AND empresa_id = ?",
                        Integer.class,
                        clienteId,
                        empresaId));

        jdbc.update("DELETE FROM demo_seed_runs WHERE seed_key = 'development-catalog-v2'");
        jdbc.execute(
                "ALTER TABLE demo_seed_runs ADD CONSTRAINT ck_demo_seed_runs_fail "
                        + "CHECK (seed_key <> 'development-catalog-v2')");

        assertThrows(
                RuntimeException.class,
                () -> runner.run(new DefaultApplicationArguments(new String[0])));

        assertEquals(
                0,
                jdbc.queryForObject(
                        "SELECT COUNT(*) FROM orcamentos WHERE code = ?",
                        Integer.class,
                        CODIGO_ORCAMENTO_REMOVIDO));
        assertEquals(48, contar("orcamentos"));
        assertEquals(71, contar("itens_orcamento"));
        assertEquals(9, contar("cliente_empresas"));
        assertEquals(7, contar("demo_seed_runs"));
        assertEquals(
                0,
                jdbc.queryForObject(
                        "SELECT COUNT(*) FROM cliente_empresas WHERE cliente_id = ? AND empresa_id = ?",
                        Integer.class,
                        clienteId,
                        empresaId));

        jdbc.execute("ALTER TABLE demo_seed_runs DROP CONSTRAINT ck_demo_seed_runs_fail");
        jdbc.update(
                "UPDATE execucoes_ensaios SET report_reference = ? "
                        + "WHERE orcamento_id = (SELECT id FROM orcamentos WHERE code = ?)",
                "LAUDO-DEMO-MANTIDO",
                "DEMO-SEED-2026-005");
        jdbc.update(
                "DELETE FROM demo_seed_runs WHERE seed_key = 'development-technical-executions-v1'");
        runner.run(new DefaultApplicationArguments(new String[0]));

        assertEquals(49, contar("orcamentos"));
        assertEquals(73, contar("itens_orcamento"));
        assertEquals(9, contar("cliente_empresas"));
        assertEquals(8, contar("demo_seed_runs"));
        assertEquals(48, contar("execucoes_ensaios"));
        assertEquals(
                "LAUDO-DEMO-MANTIDO",
                jdbc.queryForObject(
                        "SELECT report_reference FROM execucoes_ensaios "
                                + "WHERE orcamento_id = (SELECT id FROM orcamentos WHERE code = ?) "
                                + "AND status = 'report-published'",
                        String.class,
                        "DEMO-SEED-2026-005"));
        assertEquals(
                0,
                jdbc.queryForObject(
                        "SELECT COUNT(*) FROM cliente_empresas WHERE cliente_id = ? AND empresa_id = ?",
                        Integer.class,
                        clienteId,
                        empresaId));
        assertEquals("Lactec editado", buscarTexto("usuarios", "nome", "email_normalizado", EMAIL_LACTEC));
        assertEquals(false, buscarBoolean("usuarios", "ativo", "email_normalizado", EMAIL_LACTEC));
        assertTrue(
                passwordEncoder.matches(
                        senhaAtualizada,
                        buscarTexto("usuarios", "senha_hash", "email_normalizado", EMAIL_LACTEC)));
        assertEquals("Empresa demo editada", buscarTexto("empresas", "legal_name", "cnpj", CNPJ_EMPRESA_DEMO));
        assertEquals("Orçamento editado", buscarTexto("orcamentos", "name", "code", CODIGO_ORCAMENTO_DEMO));
        assertEquals(
                "Item editado",
                jdbc.queryForObject(
                        "SELECT test_type FROM itens_orcamento "
                                + "WHERE orcamento_id = (SELECT id FROM orcamentos WHERE code = ?) AND position = 1",
                        String.class,
                        CODIGO_ORCAMENTO_DEMO));
        assertArrayEquals(
                pdfAtualizado,
                jdbc.queryForObject(
                        "SELECT content FROM documentos_orcamentos "
                                + "WHERE orcamento_id = (SELECT id FROM orcamentos WHERE code = ?)",
                        byte[].class,
                        CODIGO_ORCAMENTO_LACTEC));
    }

    private int contar(String tabela) {
        return jdbc.queryForObject("SELECT COUNT(*) FROM " + tabela, Integer.class);
    }

    private String buscarTexto(String tabela, String coluna, String chave, String valor) {
        return jdbc.queryForObject(
                "SELECT " + coluna + " FROM " + tabela + " WHERE " + chave + " = ?",
                String.class,
                valor);
    }

    private boolean buscarBoolean(String tabela, String coluna, String chave, String valor) {
        return jdbc.queryForObject(
                "SELECT " + coluna + " FROM " + tabela + " WHERE " + chave + " = ?",
                Boolean.class,
                valor);
    }
}
