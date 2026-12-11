package br.ufpr.tcc.backend_lab.application.service;

import br.ufpr.tcc.backend_lab.application.dto.RelatorioSnapshot;
import br.ufpr.tcc.backend_lab.application.dto.response.ClienteResultadoDtos.SecaoSituacao;
import br.ufpr.tcc.backend_lab.application.dto.response.ClienteResultadoDtos.SituacaoEquipamento;
import br.ufpr.tcc.backend_lab.domain.model.entity.RelatorioTecnico;
import br.ufpr.tcc.backend_lab.domain.model.enums.StatusValidacaoRelatorio;
import br.ufpr.tcc.backend_lab.domain.repository.RelatorioTecnicoRepository;
import java.time.OffsetDateTime;
import java.util.Collection;
import java.util.Comparator;
import java.util.HashMap;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.Objects;
import java.util.Set;
import org.springframework.stereotype.Component;

/**
 * Calcula a situação dos equipamentos a partir das classificações técnicas já publicadas.
 * A regra é a mesma que o portal aplica aos laudos lidos do AutoLAB: vale a publicação mais
 * recente de cada tipo de análise e a situação geral é a pior classificação entre elas.
 */
@Component
public class SituacaoEquipamentoCliente {
    public static final String NAO_CONFORME = "nao-conforme";
    public static final String ALERTA = "alerta";
    public static final String NORMAL = "normal";
    public static final String SEM_LAUDO = "sem-laudo";
    public static final String SEM_CLASSIFICACAO = "sem-classificacao";

    /** Ordem de exibição e chaves da contagem. */
    public static final List<String> SITUACOES =
            List.of(NAO_CONFORME, ALERTA, NORMAL, SEM_LAUDO, SEM_CLASSIFICACAO);

    private static final String CROMATOGRAFIA = "chromatography";
    private static final String FISICO_QUIMICO = "physical-chemical";
    private static final String OUTRO_TIPO = "";

    /** Da mais grave para a menos grave; classificação fora desta lista não conta. */
    private static final List<String> GRAVIDADE = List.of(NAO_CONFORME, ALERTA, NORMAL);

    private static final Comparator<Publicacao> MAIS_RECENTE = Comparator
            .comparing(Publicacao::publishedAt, Comparator.nullsFirst(Comparator.naturalOrder()))
            .thenComparing(Publicacao::id);

    private final RelatorioTecnicoRepository relatorios;
    private final MontadorSnapshotRelatorio snapshots;

    public SituacaoEquipamentoCliente(RelatorioTecnicoRepository relatorios,
            MontadorSnapshotRelatorio snapshots) {
        this.relatorios = relatorios;
        this.snapshots = snapshots;
    }

    public static boolean conhecida(String situacao) {
        return situacao != null && SITUACOES.contains(situacao);
    }

    /** Devolve uma situação para cada equipamento pedido, mesmo sem nenhuma publicação. */
    public Map<Long, SituacaoEquipamento> calcular(
            Collection<Long> equipamentoIds, Collection<Long> empresaIds) {
        if (equipamentoIds.isEmpty() || empresaIds.isEmpty()) {
            return situacoes(equipamentoIds, List.of());
        }
        return situacoes(equipamentoIds, relatorios.buscarPublicacoesDosEquipamentos(
                equipamentoIds, empresaIds, StatusValidacaoRelatorio.VALIDATED));
    }

    /**
     * Situação de cada equipamento pelos laudos publicados para a empresa proprietária atual,
     * a mesma que os clientes dessa empresa veem. Usada pela consulta interna de equipamentos.
     */
    public Map<Long, SituacaoEquipamento> calcularPeloProprietario(Collection<Long> equipamentoIds) {
        if (equipamentoIds.isEmpty()) {
            return situacoes(equipamentoIds, List.of());
        }
        return situacoes(equipamentoIds, relatorios.buscarPublicacoesParaProprietarios(
                equipamentoIds, StatusValidacaoRelatorio.VALIDATED));
    }

    private Map<Long, SituacaoEquipamento> situacoes(
            Collection<Long> equipamentoIds, List<RelatorioTecnico> publicacoes) {
        Map<Long, Map<String, Publicacao>> recentes = new HashMap<>();
        for (RelatorioTecnico relatorio : publicacoes) {
            Publicacao publicacao = publicacao(relatorio, snapshots.conteudo(relatorio));
            recentes.computeIfAbsent(relatorio.getValidatedEquipmentId(), id -> new HashMap<>())
                    .merge(publicacao.tipo(), publicacao,
                            (atual, nova) -> MAIS_RECENTE.compare(nova, atual) > 0 ? nova : atual);
        }

        Map<Long, SituacaoEquipamento> situacoes = new LinkedHashMap<>();
        for (Long equipamentoId : equipamentoIds) {
            situacoes.put(equipamentoId, situacao(recentes.getOrDefault(equipamentoId, Map.of())));
        }
        return situacoes;
    }

    private static SituacaoEquipamento situacao(Map<String, Publicacao> porTipo) {
        if (porTipo.isEmpty()) {
            return new SituacaoEquipamento(SEM_LAUDO, null, null, null);
        }

        // Publicação sem tipo de análise não vira seção, mas a classificação dela ainda conta
        // para a situação geral: um alerta não pode sumir por falta de tipo no ensaio.
        String geral = porTipo.values().stream()
                .map(Publicacao::classificacao)
                .filter(Objects::nonNull)
                .min(Comparator.comparingInt(GRAVIDADE::indexOf))
                .orElse(SEM_CLASSIFICACAO);
        OffsetDateTime ultima = porTipo.values().stream()
                .map(Publicacao::publishedAt)
                .filter(Objects::nonNull)
                .max(Comparator.naturalOrder())
                .orElse(null);

        return new SituacaoEquipamento(geral,
                secao(porTipo.get(CROMATOGRAFIA)), secao(porTipo.get(FISICO_QUIMICO)), ultima);
    }

    private static SecaoSituacao secao(Publicacao publicacao) {
        return publicacao == null ? null : new SecaoSituacao(
                publicacao.classificacao(), publicacao.id().toString(), publicacao.publishedAt());
    }

    private static Publicacao publicacao(RelatorioTecnico relatorio, RelatorioSnapshot snapshot) {
        // Coleções de List.of/Set.of lançam NullPointerException em contains(null).
        String tipoAnalise = snapshot.analysisType();
        String tipo = tipoAnalise != null && Set.of(CROMATOGRAFIA, FISICO_QUIMICO).contains(tipoAnalise)
                ? tipoAnalise : OUTRO_TIPO;
        String classificacao = snapshot.test() == null ? null : snapshot.test().analysisClassification();
        return new Publicacao(relatorio.getId(), relatorio.getPublishedAt(), tipo,
                classificacao != null && GRAVIDADE.contains(classificacao) ? classificacao : null);
    }

    private record Publicacao(Long id, OffsetDateTime publishedAt, String tipo, String classificacao) { }
}
