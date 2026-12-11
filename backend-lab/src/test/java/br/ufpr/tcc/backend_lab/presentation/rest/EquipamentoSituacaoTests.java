package br.ufpr.tcc.backend_lab.presentation.rest;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.put;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.jsonPath;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

import br.ufpr.tcc.backend_lab.application.service.SituacaoEquipamentoCliente;
import br.ufpr.tcc.backend_lab.domain.model.entity.Usuario;
import br.ufpr.tcc.backend_lab.domain.repository.UsuarioRepository;
import br.ufpr.tcc.backend_lab.infrastructure.security.JwtService;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.boot.webmvc.test.autoconfigure.AutoConfigureMockMvc;
import org.springframework.http.MediaType;
import org.springframework.jdbc.core.JdbcTemplate;
import org.springframework.test.web.servlet.MockMvc;
import tools.jackson.databind.JsonNode;
import tools.jackson.databind.json.JsonMapper;
import tools.jackson.databind.node.ObjectNode;

/** A consulta interna de equipamentos mostra a situação pelos laudos, como o portal do cliente. */
@SpringBootTest(properties = {
        "demo.seed.enabled=true",
        "spring.datasource.url=jdbc:h2:mem:equipment_status;MODE=PostgreSQL;DB_CLOSE_DELAY=-1",
        "spring.jpa.hibernate.ddl-auto=create-drop"
})
@AutoConfigureMockMvc
class EquipamentoSituacaoTests {
    private static final String CAMINHO = "/api/equipments";
    private static final JsonMapper JSON = JsonMapper.builder().build();

    @Autowired MockMvc mockMvc;
    @Autowired JdbcTemplate jdbc;
    @Autowired UsuarioRepository usuarios;
    @Autowired JwtService jwtService;
    @Autowired SituacaoEquipamentoCliente situacoes;

    private String tokenTecnico;

    @BeforeEach
    void autenticar() {
        Usuario tecnico = usuarios.findByEmailIgnoreCase("demo.tecnico.helena@example.test").orElseThrow();
        tokenTecnico = "Bearer " + jwtService.generateToken(tecnico);
    }

    @Test
    void mostraASituacaoPelosLaudosPublicados() throws Exception {
        Map<String, String> porTag = new LinkedHashMap<>();
        for (JsonNode equipamento : listar(Map.of())) {
            porTag.put(equipamento.get("tag").asString(), equipamento.get("status").get("overall").asString());
        }

        assertEquals(Map.of(
                "DEMO-TR-HU25-01", "sem-laudo",
                "DEMO-RT-UMB-01", "alerta",
                "DEMO-TR-PIN-02", "nao-conforme",
                "DEMO-TR-ELV-01", "alerta",
                "DEMO-TR-CIC-01", "normal",
                "DEMO-TR-AUX-02", "normal"), porTag);
    }

    @Test
    void mostraAMesmaSituacaoQueOClienteDaEmpresaProprietariaVe() throws Exception {
        for (JsonNode equipamento : listar(Map.of())) {
            long id = equipamento.get("id").asLong();
            long empresaId = Long.parseLong(equipamento.get("companyId").asString());
            String doCliente = situacoes.calcular(List.of(id), List.of(empresaId)).get(id).overall();
            assertEquals(doCliente, equipamento.get("status").get("overall").asString(),
                    equipamento.get("tag").asString());
        }
    }

    @Test
    void filtraPelaSituacaoERejeitaSituacaoDesconhecida() throws Exception {
        List<String> emAlerta = listar(Map.of("status", "alerta")).valueStream()
                .map(equipamento -> equipamento.get("tag").asString()).toList();
        assertEquals(List.of("DEMO-RT-UMB-01", "DEMO-TR-ELV-01"), emAlerta);

        mockMvc.perform(get(CAMINHO).param("status", "ATENCAO").header("Authorization", tokenTecnico))
                .andExpect(status().isBadRequest());
    }

    @Test
    void laudosPublicadosParaOutraEmpresaNaoContamDepoisDaTroca() throws Exception {
        // Os laudos do DEMO-TR-PIN-02 foram publicados para a distribuidora. Se o equipamento passa
        // para a geradora, os clientes da geradora não veem esses laudos, e o portal interno também não.
        JsonNode equipamento = listar(Map.of("search", "DEMO-TR-PIN-02")).get(0);
        String empresaOriginal = equipamento.get("companyId").asString();
        String outraEmpresa = jdbc.queryForObject(
                "SELECT CAST(id AS VARCHAR(20)) FROM empresas WHERE cnpj = '87654321000198'", String.class);
        try {
            editar(equipamento, outraEmpresa)
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.status.overall").value("sem-laudo"));
        } finally {
            editar(equipamento, empresaOriginal)
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.status.overall").value("nao-conforme"))
                    .andExpect(jsonPath("$.status.chromatography.classification").value("nao-conforme"));
        }
    }

    private JsonNode listar(Map<String, String> parametros) throws Exception {
        var requisicao = get(CAMINHO).header("Authorization", tokenTecnico);
        parametros.forEach(requisicao::param);
        String corpo = mockMvc.perform(requisicao).andExpect(status().isOk())
                .andReturn().getResponse().getContentAsString();
        return JSON.readTree(corpo);
    }

    private org.springframework.test.web.servlet.ResultActions editar(JsonNode equipamento, String empresaId)
            throws Exception {
        ObjectNode corpo = ((ObjectNode) equipamento).deepCopy();
        corpo.remove(List.of("id", "owner", "status"));
        corpo.put("companyId", empresaId);
        return mockMvc.perform(put(CAMINHO + "/{id}", equipamento.get("id").asLong())
                .header("Authorization", tokenTecnico)
                .contentType(MediaType.APPLICATION_JSON)
                .content(JSON.writeValueAsString(corpo)));
    }
}
