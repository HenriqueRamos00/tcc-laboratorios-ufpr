package br.ufpr.tcc.backend_lab.application.usecase;

import br.ufpr.tcc.backend_lab.application.dto.response.ClienteResultadoDtos.SituacaoEquipamento;
import br.ufpr.tcc.backend_lab.application.dto.response.EquipamentoResponse;
import br.ufpr.tcc.backend_lab.application.service.SituacaoEquipamentoCliente;
import br.ufpr.tcc.backend_lab.domain.exception.RegraNegocioException;
import br.ufpr.tcc.backend_lab.domain.model.entity.Equipamento;
import br.ufpr.tcc.backend_lab.domain.model.entity.TipoEquipamento;
import br.ufpr.tcc.backend_lab.domain.repository.EquipamentoRepository;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import lombok.RequiredArgsConstructor;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

@Service
@RequiredArgsConstructor
public class ListEquipamentosUseCase {
	private final EquipamentoRepository equipamentoRepository;
	private final SituacaoEquipamentoCliente situacoes;

	/**
	 * Lista os equipamentos ativos com a situação pelos laudos publicados, a mesma que o portal
	 * do cliente mostra. Como a situação vem dos snapshots, o filtro por ela é feito em memória.
	 */
	@Transactional(readOnly = true)
	public List<EquipamentoResponse> execute(String search, TipoEquipamento type, String status) {
		if (status != null && !SituacaoEquipamentoCliente.conhecida(status)) {
			throw RegraNegocioException.dadosInvalidos("Situação de equipamento inválida");
		}
		String busca = search == null ? "" : search.trim().toLowerCase(Locale.ROOT);
		List<Equipamento> encontrados = equipamentoRepository.pesquisarEquipamentos(busca, type);
		Map<Long, SituacaoEquipamento> situacoesPorId = situacoes.calcularPeloProprietario(
				encontrados.stream().map(Equipamento::getId).toList());
		return encontrados.stream()
				.map(equipamento -> EquipamentoResponse.fromEntity(
						equipamento, situacoesPorId.get(equipamento.getId())))
				.filter(equipamento -> status == null || status.equals(equipamento.status().overall()))
				.toList();
	}
}
