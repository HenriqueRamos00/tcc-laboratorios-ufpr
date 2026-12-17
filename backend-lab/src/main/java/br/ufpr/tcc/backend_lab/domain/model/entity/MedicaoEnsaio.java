package br.ufpr.tcc.backend_lab.domain.model.entity;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.FetchType;
import jakarta.persistence.GeneratedValue;
import jakarta.persistence.GenerationType;
import jakarta.persistence.Id;
import jakarta.persistence.JoinColumn;
import jakarta.persistence.ManyToOne;
import jakarta.persistence.Table;
import jakarta.persistence.UniqueConstraint;
import java.math.BigDecimal;
import lombok.Getter;
import lombok.NoArgsConstructor;
import lombok.Setter;
import org.hibernate.annotations.Check;

/**
 * Medicao de um ensaio, cujo resultado tem forma declarada por tipoResultado.
 *
 * A restricao amarra o preenchimento ao tipo declarado, e nao proibe simplesmente que tudo
 * fique nulo. Medicao nao realizada e medicao sem deteccao sao casos legitimos em que nem
 * quantidade nem resultado textual existem, e os dois significam coisas diferentes: numero,
 * nada detectado e ensaio nao realizado sao tres desfechos distintos, e colapsar um no outro
 * faz o laudo afirmar ausencia de substancia onde houve apenas ausencia de ensaio. O que a
 * restricao impede e a combinacao incoerente, como tipo quantidade sem valor ou tipo textual
 * com numero.
 *
 * A regra ja era cobrada pela aplicacao, em ValidadorDadosEnsaio. Aqui ela passa a valer
 * tambem para quem gravar por fora dela.
 */
@Entity
@Table(name = "medicoes_ensaios", uniqueConstraints = @UniqueConstraint(
        name = "uk_medicao_codigo_execucao", columnNames = {"execucao_id", "codigo"}))
@Check(name = "ck_medicao_resultado_por_tipo", constraints = """
        (tipo_resultado = 'quantity'
             AND quantidade IS NOT NULL AND resultado_textual IS NULL)
        OR (tipo_resultado = 'text'
             AND resultado_textual IS NOT NULL AND quantidade IS NULL)
        OR (tipo_resultado IN ('not-detected', 'not-performed')
             AND quantidade IS NULL AND resultado_textual IS NULL)
        """)
@Getter
@Setter
@NoArgsConstructor
public class MedicaoEnsaio {
    @Id
    @GeneratedValue(strategy = GenerationType.IDENTITY)
    private Long id;

    @ManyToOne(optional = false, fetch = FetchType.LAZY)
    @JoinColumn(name = "execucao_id", nullable = false)
    private ExecucaoEnsaio execucao;

    @Column(nullable = false, length = 80)
    private String codigo;

    @Column(nullable = false, length = 200)
    private String nome;

    @Column(nullable = false)
    private int posicao;

    @Column(length = 40)
    private String unidade;

    @Column(length = 255)
    private String metodo;

    @Column(name = "limite_referencia", length = 255)
    private String limiteReferencia;

    @Column(name = "tipo_resultado", nullable = false, length = 20)
    private String tipoResultado;

    @Column(precision = 24, scale = 8)
    private BigDecimal quantidade;

    @Column(name = "resultado_textual", length = 2000)
    private String resultadoTextual;
}
