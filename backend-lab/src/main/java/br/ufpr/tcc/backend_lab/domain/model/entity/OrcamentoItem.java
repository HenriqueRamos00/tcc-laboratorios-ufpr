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

import lombok.Getter;
import lombok.NoArgsConstructor;
import lombok.Setter;

import java.math.BigDecimal;

/**
 * Item de um orcamento, identificado pela posicao que ocupa dentro dele.
 *
 * A chave primaria e artificial e nao composta de propria vontade: o candidato natural a
 * compor a chave seria a posicao, e ela muda quando o usuario reordena os itens, enquanto
 * chave primaria nao pode mudar. A identidade do item dentro do orcamento fica garantida
 * pela restricao de unicidade, que impede dois itens do mesmo orcamento ocuparem a mesma
 * posicao sem transformar a posicao em chave.
 */
@Entity
@Table(name = "itens_orcamento", uniqueConstraints = @UniqueConstraint(
        name = "uk_itens_orcamento_posicao", columnNames = {"orcamento_id", "position"}))
@Getter
@Setter
@NoArgsConstructor
public class OrcamentoItem {
    @Id
    @GeneratedValue(strategy = GenerationType.IDENTITY)
    private Long id;

    @ManyToOne(optional = false, fetch = FetchType.LAZY)
    @JoinColumn(name = "orcamento_id", nullable = false)
    private Orcamento orcamento;

    @Column(nullable = false)
    private int position;

    @Column(nullable = false, length = 200)
    private String testType;

    @Column(nullable = false)
    private int sampleCount;

    @Column(length = 255)
    private String standard;

    @Column(nullable = false, precision = 18, scale = 2)
    private BigDecimal unitPrice;
}
