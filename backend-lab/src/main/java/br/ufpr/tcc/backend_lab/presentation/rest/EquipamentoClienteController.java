package br.ufpr.tcc.backend_lab.presentation.rest;

import br.ufpr.tcc.backend_lab.application.dto.response.ClienteResultadoDtos.AnalisePublicada;
import br.ufpr.tcc.backend_lab.application.dto.response.ClienteResultadoDtos.EquipamentoCliente;
import br.ufpr.tcc.backend_lab.application.dto.response.ClienteResultadoDtos.Pagina;
import br.ufpr.tcc.backend_lab.application.usecase.ListarAnalisesEquipamentoClienteUseCase;
import br.ufpr.tcc.backend_lab.application.usecase.ListarEquipamentosClienteUseCase;
import br.ufpr.tcc.backend_lab.application.usecase.ObterEquipamentoClienteUseCase;
import br.ufpr.tcc.backend_lab.domain.exception.RegraNegocioException;
import java.util.Map;
import org.springframework.security.core.Authentication;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.PathVariable;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RequestParam;
import org.springframework.web.bind.annotation.RestController;

@RestController
@RequestMapping("/api/client/equipments")
public class EquipamentoClienteController {
    private final ListarEquipamentosClienteUseCase listar;
    private final ObterEquipamentoClienteUseCase obter;
    private final ListarAnalisesEquipamentoClienteUseCase listarAnalises;

    public EquipamentoClienteController(ListarEquipamentosClienteUseCase listar,
            ObterEquipamentoClienteUseCase obter,
            ListarAnalisesEquipamentoClienteUseCase listarAnalises) {
        this.listar = listar;
        this.obter = obter;
        this.listarAnalises = listarAnalises;
    }

    @GetMapping
    public Pagina<EquipamentoCliente> listar(
            Authentication authentication,
            @RequestParam(defaultValue = "1") int page,
            @RequestParam(defaultValue = "20") int pageSize,
            @RequestParam(required = false) Long companyId,
            @RequestParam(required = false) String search,
            @RequestParam(required = false) String status) {
        return listar.executar(usuarioId(authentication), page, pageSize, companyId, search, status);
    }

    @GetMapping("/status-counts")
    public Map<String, Long> contarSituacoes(Authentication authentication,
            @RequestParam(required = false) Long companyId,
            @RequestParam(required = false) String search) {
        return listar.contarSituacoes(usuarioId(authentication), companyId, search);
    }

    @GetMapping("/{id}")
    public EquipamentoCliente obter(Authentication authentication,
            @PathVariable String id) {
        return obter.executar(usuarioId(authentication), id);
    }

    @GetMapping("/{id}/analyses")
    public Pagina<AnalisePublicada> listarAnalises(
            Authentication authentication, @PathVariable String id,
            @RequestParam(defaultValue = "1") int page,
            @RequestParam(defaultValue = "20") int pageSize,
            @RequestParam(required = false) Long companyId,
            @RequestParam(required = false) Long quoteId) {
        return listarAnalises.executar(usuarioId(authentication), id, page, pageSize,
                companyId, quoteId);
    }

    private static Long usuarioId(Authentication authentication) {
        if (authentication != null && authentication.getDetails() instanceof Long value) {
            return value;
        }
        throw RegraNegocioException.naoAutenticado("Sessão de cliente inválida");
    }
}
