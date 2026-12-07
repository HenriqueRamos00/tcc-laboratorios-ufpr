package br.ufpr.tcc.backend_lab.application.usecase;

import br.ufpr.tcc.backend_lab.application.dto.RelatorioSnapshot;
import br.ufpr.tcc.backend_lab.application.dto.response.ClienteResultadoDtos.AnalisePublicadaRef;
import br.ufpr.tcc.backend_lab.application.dto.response.ClienteResultadoDtos.EmpresaRef;
import br.ufpr.tcc.backend_lab.application.dto.response.ClienteResultadoDtos.EquipamentoCliente;
import br.ufpr.tcc.backend_lab.application.dto.response.ClienteResultadoDtos.Pagina;
import br.ufpr.tcc.backend_lab.application.dto.response.ClienteResultadoDtos.SituacaoEquipamento;
import br.ufpr.tcc.backend_lab.application.service.AcessoClienteAtual;
import br.ufpr.tcc.backend_lab.application.service.MontadorSnapshotRelatorio;
import br.ufpr.tcc.backend_lab.application.service.PaginacaoCliente;
import br.ufpr.tcc.backend_lab.application.service.ProjecaoResultadoCliente;
import br.ufpr.tcc.backend_lab.application.service.SituacaoEquipamentoCliente;
import br.ufpr.tcc.backend_lab.domain.exception.RegraNegocioException;
import br.ufpr.tcc.backend_lab.domain.model.entity.Equipamento;
import br.ufpr.tcc.backend_lab.domain.model.enums.StatusValidacaoRelatorio;
import br.ufpr.tcc.backend_lab.domain.repository.EquipamentoRepository;
import br.ufpr.tcc.backend_lab.domain.repository.RelatorioTecnicoRepository;
import java.util.HashMap;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import org.springframework.data.domain.Page;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

@Service
public class ListarEquipamentosClienteUseCase {
    private static final int TAMANHO_MAXIMO_BUSCA = 100;
    private final EquipamentoRepository equipamentos;
    private final RelatorioTecnicoRepository relatorios;
    private final AcessoClienteAtual acessoCliente;
    private final MontadorSnapshotRelatorio snapshots;
    private final ProjecaoResultadoCliente projecao;
    private final SituacaoEquipamentoCliente situacoes;

    public ListarEquipamentosClienteUseCase(EquipamentoRepository equipamentos,
            RelatorioTecnicoRepository relatorios, AcessoClienteAtual acessoCliente,
            MontadorSnapshotRelatorio snapshots, ProjecaoResultadoCliente projecao,
            SituacaoEquipamentoCliente situacoes) {
        this.equipamentos = equipamentos;
        this.relatorios = relatorios;
        this.acessoCliente = acessoCliente;
        this.snapshots = snapshots;
        this.projecao = projecao;
        this.situacoes = situacoes;
    }

    @Transactional(readOnly = true)
    public Pagina<EquipamentoCliente> executar(
            Long usuarioId, int pagina, int tamanho, Long empresaId, String busca, String situacao) {
        PaginacaoCliente.validar(pagina, tamanho);
        String termo = termo(busca);
        String situacaoPedida = situacao(situacao);
        Escopo escopo = escopo(usuarioId, empresaId);
        if (escopo == null) {
            return paginaVazia(pagina, tamanho);
        }

        if (situacaoPedida == null) {
            Page<Equipamento> resultado = equipamentos.listarCliente(escopo.autorizadas(),
                    empresaId, termo, PaginacaoCliente.equipamentos(pagina, tamanho));
            List<Equipamento> daPagina = resultado.getContent();
            var situacoesDaPagina = situacoes.calcular(ids(daPagina), escopo.daConsulta());
            return new Pagina<>(itens(daPagina, escopo.daConsulta(), situacoesDaPagina),
                    pagina, tamanho, resultado.getTotalElements());
        }

        // A situação é calculada a partir dos snapshots publicados, que o banco não sabe filtrar.
        // O recorte vem inteiro, é filtrado em memória e só então paginado.
        List<Equipamento> todos = equipamentos.listarTodosCliente(escopo.autorizadas(), empresaId, termo);
        var situacoesDeTodos = situacoes.calcular(ids(todos), escopo.daConsulta());
        List<Equipamento> filtrados = todos.stream()
                .filter(equipamento -> situacaoPedida.equals(
                        situacoesDeTodos.get(equipamento.getId()).overall()))
                .toList();
        int inicio = (int) Math.min((long) (pagina - 1) * tamanho, filtrados.size());
        int fim = Math.min(inicio + tamanho, filtrados.size());
        List<Equipamento> daPagina = filtrados.subList(inicio, fim);
        return new Pagina<>(itens(daPagina, escopo.daConsulta(), situacoesDeTodos),
                pagina, tamanho, filtrados.size());
    }

    /** Quantos equipamentos do recorte (empresa e busca) estão em cada situação. */
    @Transactional(readOnly = true)
    public Map<String, Long> contarSituacoes(Long usuarioId, Long empresaId, String busca) {
        String termo = termo(busca);
        Map<String, Long> contagem = new LinkedHashMap<>();
        SituacaoEquipamentoCliente.SITUACOES.forEach(situacao -> contagem.put(situacao, 0L));
        Escopo escopo = escopo(usuarioId, empresaId);
        if (escopo == null) {
            return contagem;
        }

        List<Equipamento> todos = equipamentos.listarTodosCliente(escopo.autorizadas(), empresaId, termo);
        situacoes.calcular(ids(todos), escopo.daConsulta()).values()
                .forEach(situacao -> contagem.merge(situacao.overall(), 1L, Long::sum));
        return contagem;
    }

    private Escopo escopo(Long usuarioId, Long empresaId) {
        var cliente = acessoCliente.execute(usuarioId);
        List<Long> empresasAutorizadas = acessoCliente.idsEmpresasAtivas(cliente);
        if (empresasAutorizadas.isEmpty()
                || (empresaId != null && !empresasAutorizadas.contains(empresaId))) {
            return null;
        }
        return new Escopo(empresasAutorizadas, empresaId == null ? empresasAutorizadas : List.of(empresaId));
    }

    private List<EquipamentoCliente> itens(List<Equipamento> daPagina,
            List<Long> empresasDaConsulta,
            Map<Long, SituacaoEquipamento> situacoesCalculadas) {
        List<Long> idsEquipamentos = ids(daPagina);
        Map<Long, Long> contagens = new HashMap<>();
        Map<Long, AnalisePublicadaRef> recentes = new HashMap<>();
        if (!idsEquipamentos.isEmpty()) {
            relatorios.contarExecucoesPublicadasPorEquipamento(idsEquipamentos,
                    empresasDaConsulta, StatusValidacaoRelatorio.VALIDATED)
                    .forEach(contagem -> contagens.put(
                            contagem.getEquipmentId(), contagem.getAnalysisCount()));
            relatorios.buscarPublicacaoMaisRecentePorEquipamento(idsEquipamentos,
                    empresasDaConsulta, StatusValidacaoRelatorio.VALIDATED)
                    .forEach(relatorio -> {
                        RelatorioSnapshot snapshot = snapshots.conteudo(relatorio);
                        recentes.put(relatorio.getValidatedEquipmentId(),
                                projecao.referencia(relatorio, snapshot));
                    });
        }

        return daPagina.stream()
                .map(equipamento -> projetar(equipamento,
                        contagens.getOrDefault(equipamento.getId(), 0L),
                        recentes.get(equipamento.getId()),
                        situacoesCalculadas.get(equipamento.getId())))
                .toList();
    }

    private EquipamentoCliente projetar(Equipamento equipamento,
            long contagem, AnalisePublicadaRef recente,
            SituacaoEquipamento situacao) {
        var empresa = equipamento.getEmpresa();
        return new EquipamentoCliente(
                equipamento.getId().toString(),
                new EmpresaRef(empresa.getId().toString(), empresa.getLegalName()),
                equipamento.getNumeroSerie(), equipamento.getTag(), equipamento.getTipo().name(),
                equipamento.getSubestacao(), equipamento.getTensaoPrimaria(),
                equipamento.getFabricante(), equipamento.getAnoFabricacao(),
                equipamento.getPotenciaMva(), equipamento.getTipoOleo(),
                equipamento.getVolumeOleoLitros(), contagem, recente, situacao);
    }

    private static String termo(String busca) {
        String termo = busca == null ? "" : busca.trim();
        if (termo.length() > TAMANHO_MAXIMO_BUSCA) {
            throw RegraNegocioException.dadosInvalidos(
                    "A busca de equipamentos deve ter no máximo 100 caracteres");
        }
        return termo.toLowerCase(Locale.ROOT);
    }

    private static String situacao(String situacao) {
        if (situacao == null) {
            return null;
        }
        if (!SituacaoEquipamentoCliente.conhecida(situacao)) {
            throw RegraNegocioException.dadosInvalidos("Situação de equipamento inválida");
        }
        return situacao;
    }

    private static List<Long> ids(List<Equipamento> lista) {
        return lista.stream().map(Equipamento::getId).toList();
    }

    private static Pagina<EquipamentoCliente> paginaVazia(
            int pagina, int tamanho) {
        return new Pagina<>(List.of(), pagina, tamanho, 0);
    }

    private record Escopo(List<Long> autorizadas, List<Long> daConsulta) { }
}
