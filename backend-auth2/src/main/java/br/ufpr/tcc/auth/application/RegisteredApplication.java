package br.ufpr.tcc.auth.application;

import br.ufpr.tcc.auth.shared.identifier.Tsid;
import jakarta.persistence.Column;
import jakarta.persistence.Convert;
import jakarta.persistence.Entity;
import jakarta.persistence.Id;
import jakarta.persistence.Table;
import jakarta.persistence.UniqueConstraint;
import java.time.OffsetDateTime;
import lombok.AccessLevel;
import lombok.Getter;
import lombok.NoArgsConstructor;
import lombok.experimental.Accessors;
import org.hibernate.type.NumericBooleanConverter;

/**
 * Aplicacao do Lactec registrada para consumir este servico. O contrato publico chama isto
 * de service nas rotas e no JSON; o modelo chama de aplicacao, que e a palavra que o
 * cliente usa.
 *
 * A classe e de pacote de proposito: quem precisar dela trabalha dentro desta
 * funcionalidade, e o compilador recusa o acesso de fora em vez de deixar a regra para o
 * revisor.
 */
@Entity
@Table(name = "APPLICATION",
        uniqueConstraints = @UniqueConstraint(name = "UK_APPLICATION_CODE", columnNames = "CODE"))
@NoArgsConstructor(access = AccessLevel.PROTECTED)
@Accessors(fluent = true)
class RegisteredApplication {

    @Id
    @Tsid
    @Column(name = "ID")
    private Long id;

    @Column(name = "CODE", length = 80)
    @Getter(AccessLevel.PACKAGE)
    private String code;

    @Column(name = "NAME", length = 150)
    @Getter(AccessLevel.PACKAGE)
    private String name;

    @Column(name = "ACTIVE")
    @Convert(converter = NumericBooleanConverter.class)
    private boolean active;

    @Column(name = "CREATED_AT")
    private OffsetDateTime createdAt;

    @Column(name = "UPDATED_AT")
    private OffsetDateTime updatedAt;

    /**
     * Aplicacao nova nasce ativa. O identificador fica nulo de proposito, para o gerador do
     * Hibernate atribui-lo antes do INSERT: instancia que ja chega com identificador faz o
     * save() do Spring Data trata-la como registro existente e cair em merge(), que emite um
     * SELECT antes de cada INSERT.
     */
    static RegisteredApplication registered(String name, String code) {
        RegisteredApplication application = new RegisteredApplication();
        OffsetDateTime now = OffsetDateTime.now();
        application.name = name;
        application.code = code;
        application.active = true;
        application.createdAt = now;
        application.updatedAt = now;
        return application;
    }

    long id() {
        return id;
    }

    boolean active() {
        return active;
    }
}
