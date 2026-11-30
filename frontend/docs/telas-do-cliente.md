# Portal do Cliente Lactec: telas implementadas

Registro do que foi construído a partir das telas aprovadas (`HU003` a `HU010`) e
do documento de histórias de usuário. Serve para a revisão: cada seção diz o que
foi feito, qual decisão foi tomada onde a documentação e a tela divergiam, e o
que ficou pendente.

## Como rodar

```bash
# a porta do host é parametrizável; o padrão continua 4200
PORTAL_WEB_PORT=4300 docker compose up -d --build web
```

Acesse `http://localhost:4300`. Autentique um cliente cadastrado na fonte da API C#.
O login de desenvolvimento foi removido; consulte a [integração de autenticação](../../backend-portal-web/README.md#autenticação-do-portal-do-cliente).

## A linha de etapas

`src/app/model/analysis-pipeline.ts` é a fonte única do fluxo. São **14 etapas
em uma linha só**, atravessando três sistemas:

```
Qualificação → Em análise pela área → Elaborando proposta → Em negociação →
Aprovado pelo cliente → Aguardando entrega da amostra → Recebido →
Protocolado → Em execução → Completo →
Validado → Finalizado → Elaborando relatório → Relatório publicado
```

O cliente vê essa linha em **três recortes**, que são exatamente os três modais
das telas. Eles se sobrepõem nas bordas de propósito, porque a última etapa de
um é a primeira do próximo: é assim que a tela mostra a passagem de bastão:

| Recorte | Etapas | Tela |
|---|---|---|
| Status da Proposta | Qualificação → Recebido | HU003_01 e HU003_02 |
| Etapas da Análise Técnica das amostras | Recebido → Completo | HU003_03 |
| Procedimento dos Laboratórios | Completo → Relatório publicado | HU003_04 |

**Cancelamento encerra a solicitação em qualquer ponto.** A situação vira
terminal, a linha para de avançar, o registro passa a aparecer na aba
*Cancelados* e a etapa alcançada continua guardada, para o cliente ver até onde
o processo chegou. Sair de *Em negociação* é a única transição que o cliente
controla: aceitar leva a *Aprovado pelo cliente*, recusar encerra.

### Divergências entre o documento e as telas

O documento foi seguido, com três exceções onde a tela é mais recente e foi
tratada como a fonte correta:

1. **"Protocolado" e "Em execução"** aparecem no modal de análise técnica
   (HU003_03) e **não constam** da lista escrita do critério 3 da HU-03. Foram
   incluídos na linha.
2. **O texto de confirmação da recusa.** O documento pede "Tem certeza que
   deseja recusar este orçamento? Esta ação não poderá ser desfeita." com botões
   "Confirmar"/"Cancelar"; a tela HU010 usa `Deseja realmente recusar o orçamento
   "<nome>"?` com "Rejeitar"/"Cancelar". Ficou como está na tela.
3. **Endereço para envio do relatório.** A tela HU008_03 mostra só duas seções
   (cobrança e aprovação), mas o critério 5 da HU-09 e a descrição do Anexo II
   exigem a seção de envio do relatório com a opção "Mesmo endereço da cobrança".
   Ela foi incluída como seção 2, e a aprovação virou a 3. **Ponto a confirmar
   na revisão.**

## Telas

| História | Rota | Estado |
|---|---|---|
| HU-02/03 Listagem e status | `/cliente/orcamentos` | Já existia; ligada à linha de etapas e aos três recortes |
| HU-04 Conclusão da análise | `/cliente/relatorios` | Novo |
| HU-05 Listagem de equipamentos | `/cliente/equipamentos` | Novo |
| HU-06 Detalhes do equipamento | `/cliente/equipamentos/:id` | Novo |
| HU-07 Indicadores de saúde | `/cliente/equipamentos/:id/indicadores` | Novo |
| HU-08 Detalhes do orçamento | `/cliente/orcamentos/:id` | Novo |
| HU-09 Termo de aceite | `/cliente/orcamentos/:id/aceite` | Novo |
| HU-10 Recusa | diálogo em `/cliente/orcamentos/:id` | Novo |

## Situação dos equipamentos pelos laudos assinados

A listagem (`/cliente/equipamentos`) tem a coluna **Situação** e, acima da tabela, o filtro
por situação em botões com a contagem de cada uma.

- **Classificação pela cor.** A situação vem da cor com que o laudo assinado pinta a célula
  RESULTADO: verde é Normal, amarelo é Alerta, vermelho é Não conforme. O texto do rótulo
  não decide nada: um rótulo "NORMAL" numa célula amarela é Alerta. Cor que não é nenhuma
  das três deixa o laudo sem classificação, e o rótulo continua aparecendo, sem cor. A
  situação do equipamento é a pior entre cromatografia e físico-química, cada uma tirada
  do laudo mais recente que tem a seção, entre todos os laudos de todos os protocolos do
  equipamento. Laudo sem as tabelas de RESULTADO (PCB, por exemplo) não decide nada:
  equipamento que só tem laudos assim fica "Sem laudo", e "Sem classificação" fica para a
  seção lida cuja cor não foi reconhecida. A tela de
  indicadores usa a mesma regra no selo de cada laudo e na faixa de conformidade.
- **Pílulas.** A situação sai numa pílula preenchida pela cor do estado, do componente base
  `shared/components/status-pill`, que tem duas versões com as mesmas classes de forma
  (`STATUS_PILL_CLASS`: `h-6`, `w-40`, `rounded-full`, `px-2`, `text-xs font-semibold`):
  - `app-status-pill`, o rótulo, um `span` sem ação. Os tons usam os pares da tarja de
    conformidade do `@theme`, que já foram medidos para texto por cima: Normal é
    `bg-lactec-tarja-normal` com texto branco (6,47:1), Alerta é `bg-lactec-tarja-alerta`
    com `text-lactec-on-tarja-alerta` (7,60:1) e Não conforme é
    `bg-lactec-tarja-nao-conforme` com texto branco (8,38:1). "Sem laudo" e "Sem
    classificação" usam o tom neutro, `bg-lactec-muted` com texto branco (4,91:1). Os tons
    de feedback (`success`, `warning`, `danger`) não entram porque branco sobre `danger`
    dá 3,96:1 e sobre `warning` dá 2,15:1.
  - `app-status-pill-button`, o botão, um `button` com a mesma pílula no tom neutro e o
    ícone `sync` do Material Icons antes do texto "Atualizar". Sem sublinhado, com foco
    visível. Enquanto atualiza, o ícone gira (`animate-spin`, parado para quem pede menos
    movimento), o texto vira "Atualizando" e o botão fica `disabled` e `aria-busy`.

  `app-equipment-status` (`shared/components/equipment-status`) decide qual das duas entra
  e **reserva o espaço**: o próprio elemento tem `h-6 w-40`, igual à pílula, em todas as
  variantes. Trocar rótulo, botão e "Atualizando" não muda a largura da coluna nem a altura
  da linha. Por isso a falha não abre uma segunda linha de texto: o botão passa a dizer
  "Tentar de novo" e o aviso "Não foi possível atualizar a situação de ..." vai para o
  leitor de tela (`role="alert"`, `sr-only`). A tabela de ensaios da tela de indicadores usa
  o mesmo `app-status-pill` na coluna de classificação.
- **Fila da página exibida.** Ao exibir uma página da lista, as linhas visíveis que a API
  devolveu com `status: null` são pedidas sozinhas e **na hora**, sem esperar a conexão de
  avisos, num único `POST /api/equipments/status/refresh` com os identificadores da página
  (em fatias de 100, o teto da API). Assim a fila anda mesmo quando os avisos não abrem
  (429 por abas demais, rede que barra o fluxo), e o resultado aparece na próxima carga da
  lista. A API põe esses equipamentos **na frente da fila** e responde 202 com
  `{ accepted, pending }`; as linhas de `pending` ficam em "Atualizando", e é a resposta do
  servidor que diz quais estão na fila. Mudar de página, de busca ou de filtro pede a
  página nova (uma vez por carregamento): isso só reordena a fila no servidor, não
  interrompe nem repete nada, e os eventos nunca disparam pedido. Identificador que o
  servidor diz já ter situação recarrega a página em silêncio, uma vez. Linha sem o campo
  `status` (API sem a projeção) não entra no lote.
- **Cada linha escuta o próprio equipamento.** A fila lê um equipamento por vez e, a cada
  um concluído, a API manda `equipamento.atualizado`
  (`{ id, previous, current, row, failed }`) em `GET /api/events`: a situação que o
  equipamento tinha antes (`null` se ainda não tinha), a de agora e a linha pronta, igual à
  da lista filtrada. A linha com aquele `id` troca para a pílula de `row.status` na hora,
  sem recarregar a lista; evento de outro equipamento não mexe nas linhas. Se o item
  falhou (`row` nulo), a linha volta ao botão, que passa a dizer "Tentar de novo". Não há
  teto de tempo: a linha fica em "Atualizando" até o evento dela chegar.
- **Contagens e linhas ao vivo.** A tela usa o próprio evento, sem pedir nada ao servidor:
  - **Contagem.** Sem busca digitada, quando `previous` é diferente de `current` o botão
    de `previous` perde um (se havia) e o de `current` ganha um, na hora. Evento com as
    duas iguais, ou de item que falhou, não muda número nenhum. **Todos não muda com
    evento**: ele é o total da lista completa, que já conta o equipamento antes de ele ter
    situação; ganhar situação só o faz entrar num dos outros botões.
  - **Com busca digitada** a tela não sabe se o equipamento do evento bate com a busca,
    então não soma: pede `GET /api/equipments/status/counts` com a busca, agrupando o que
    chegar em `STATUS_COUNT_REFRESH_MS` (2 s) num pedido só. Nesse caso a lista filtrada
    e o total dela também não mudam com o evento, só a pílula das linhas visíveis.
  - **Conferência.** A contagem é pedida de novo ao servidor, de imediato, em
    `carga.concluida`, na conexão e em cada reconexão do canal, em `recarregar` e nas
    recargas em silêncio da página. É o que corrige a deriva de um evento perdido. Se um
    evento chega enquanto uma conferência está em viagem, a tela soma na hora e marca outra
    conferência (2 s), porque não dá para saber se a resposta já o incluía.
  - **Linha que entra no filtro.** Com filtro de situação ativo e sem busca, equipamento
    cuja situação passa a ser a do filtro soma um no total da lista ("X-Y de N" e janela
    de páginas). Se a página exibida tem menos linhas que o tamanho da página, a linha de
    `row` é inserida **na posição da ordenação**, comparando `status.sortKey` com o das
    linhas da página, que é a mesma ordem do servidor. Na página 2 em diante, se a linha
    viria antes da primeira exibida, ela pertence a uma página anterior e não é inserida.
    Página cheia nunca ganha linha: só o total muda.
  - **Linha que sai do filtro.** Fica onde está, com a pílula nova, até a próxima recarga,
    para a lista não pular debaixo do mouse; o total do filtro diminui. Se ela voltar à
    situação do filtro, o total sobe de novo e a linha não é duplicada.
  - **Sem filtro** nada muda além da pílula da linha visível: o total da lista é o de
    Todos.
  - **Sem piscar.** As inserções não passam pelo estado de carregamento da tabela e as
    linhas existentes mantêm os mesmos elementos (`trackBy` pelo `id`); a única mudança de
    posição é a das linhas abaixo da que entrou.
- **Atualizar da linha.** O clique faz `POST /api/equipments/{id}/status/refresh`, que põe
  o equipamento na frente da fila e responde 202; o botão passa a "Atualizando" e a pílula
  entra com o evento daquele equipamento. Um segundo clique na mesma linha não abre outro
  pedido. Ambiente sem a projeção recolhe o botão de todas as linhas e o do título.
- **Atualizar do título.** Na linha do título, à direita, um botão primário (o mesmo estilo
  de "Ver Detalhes", com o ícone `sync` à direita) faz `POST /api/equipments/status/sync`:
  a API busca só os identificadores dos equipamentos do cliente, na ordem da lista, e põe
  na fila só os que ainda não têm situação. Enquanto o pedido não responde, o botão fica
  `disabled` e `aria-busy`, com o ícone girando, mas o texto continua "Atualizar": ele só
  vira **"Atualizando… X de Y"** quando o servidor responde (no `POST` ou no `GET` do
  estado) que há atualização geral em andamento. Y é o que entrou na fila; se nada falta, a
  resposta vem com `running: false` e o botão volta a "Atualizar" na hora. O X anda com
  `carga.progresso` a cada equipamento lido, e as linhas da página vão trocando para a
  pílula uma a uma. Quando chega `carga.concluida` o
  botão volta para "Atualizar" e a lista é recarregada em silêncio. Trocar de página não
  altera esse estado. Não há teto de tempo: o fim vem do aviso. Falha no pedido, ou
  conclusão com algum equipamento que falhou, mostra "Não foi possível atualizar." abaixo
  do botão. Fila cheia no servidor (503) é uma falha de pedido como as outras: o botão da
  linha ou do título volta e pode ser tentado de novo.
- **Estado no servidor.** `GET /api/equipments/status/sync` (`{ running, done, total }`) é a
  fonte de verdade do botão do título. A tela consulta ao abrir a conexão de avisos, a cada
  reconexão e quando recebe `recarregar`; por isso o botão continua em "Atualizando… X de
  Y" depois de sair da tela e voltar, ou de recarregar o navegador. Se a resposta do
  pedido chega depois do aviso de conclusão, vale o que o `GET` disser.
- **Uma conexão de avisos, com reconexão.** A tela abre uma conexão com `GET /api/events`
  assim que a lista vem com o campo `status` (ou no primeiro clique). Como a página é
  pedida antes de a conexão abrir, um equipamento pode terminar sem que o evento dele
  chegue: por isso, **toda vez que a conexão abre ou reabre** (e quando recebe
  `recarregar`), a tela recarrega a lista em silêncio, confere o estado pelo `GET` e pede
  de novo as linhas que continuam sem situação (o servidor não duplica). A recarga
  silenciosa não atropela uma carga da lista que já esteja em andamento. Conexão que cai,
  que a API recusa ou encerra (30 minutos) é reaberta sozinha com `Last-Event-ID`, com
  espera de 3 s que cresce até 30 s enquanto falha (`reconnectingServerEvents`). Enquanto
  os avisos não abrem, as linhas pedidas ficam em "Atualizando" e o título mostra o último
  andamento que o servidor informou.
- **Avisos sem `EventSource`.** O `EventSource` do navegador não manda cabeçalho, e a API só
  aceita o token no `Authorization`. `services/server-events.ts` lê o fluxo pelo
  `HttpClient`, que passa pelo interceptor como as demais chamadas.
- **Filtro em botões com a contagem.** No lugar do antigo `select`, uma linha de botões
  acima da tabela (`app-status-filter`, em `shared/components/status-filter`): Todos, Não
  conforme, Alerta, Normal, Sem laudo e, só quando a contagem é maior que zero, Sem
  classificação. A ordem é a de `EQUIPMENT_STATUS_ORDER`, do pior para o melhor. Cada botão
  tem o rótulo à esquerda e a quantidade à direita, e clicar filtra por aquela situação;
  clicar de novo no botão ativo, ou em Todos, volta à lista completa. O filtro e a paginação
  continuam no servidor, numa consulta à projeção local (`?status=`).
  - **Cores.** Os botões de situação reaproveitam `STATUS_PILL_TONE_CLASS`, os mesmos pares
    da pílula da tabela, então botão e pílula nunca divergem: Não conforme é branco sobre
    `tarja-nao-conforme` (8,38:1), Alerta é `ink` sobre `tarja-alerta` (7,60:1), Normal é
    branco sobre `tarja-normal` (6,47:1) e Sem laudo e Sem classificação são branco sobre
    `muted` (4,91:1). Amarelo com texto branco não entra: daria 2,15:1. Todos não é
    situação e fica em contorno (`ink` sobre `paper`, 16,33:1, borda `line-control`).
  - **Escolhido sem depender da cor.** O botão ativo tem `aria-pressed="true"`, troca o
    ícone de círculo vazio por `check_circle` e ganha um anel `ink` afastado do
    preenchimento (15,06:1 contra o fundo da página). O foco é o contorno `primary` do
    resto do portal, mais afastado que o anel (4,18:1 contra o fundo, 3,60:1 contra o anel).
  - **Nome acessível.** Cada botão se anuncia com a situação e a quantidade ("Alerta: 12
    equipamentos"), e o grupo é descrito pelo texto de apoio.
  - **Tamanho e quebra.** `min-h-11` (44px) em qualquer largura, linha com `flex-wrap`, e
    abaixo de `sm` os botões crescem para dividir a linha, sem rolagem horizontal. O
    número usa `tabular-nums` num espaço de largura mínima fixa: enquanto a contagem
    carrega entra um marcador do mesmo tamanho, e nada se desloca quando ela chega.
  - **De onde vêm os números.** `GET /api/equipments/status/counts`, com a mesma busca da
    lista. A contagem é pedida ao abrir e a cada mudança de busca; daí em diante ela anda
    com os eventos e é conferida com o servidor nos momentos descritos em "Contagens e
    linhas ao vivo". O número de Todos é o total da lista sem filtro; com filtro ativo e busca nova ele não é conhecido e sai
    um traço ("quantidade indisponível"), como sai nas situações se a contagem falhar.
  - **O que não entra.** As quantidades por situação contam só os equipamentos que já
    tiveram os laudos lidos; os demais aparecem em Todos e são atualizados ao serem
    exibidos. Por isso a soma dos botões pode ser menor que o Todos, e o texto de apoio
    abaixo da linha diz isso. Onde a situação não existe (resposta 404
    `equipment-status-unavailable`) a linha de botões some e a contagem não é pedida de novo.
- **De onde vem o dado.** A API lê os laudos numa rodada diária às 06:00, só dos CNPJs
  ativados, e a primeira carga de um cliente grande leva mais de um dia. Os pedidos da
  tela (página exibida, linha e título) entram numa fila que lê um equipamento por vez, e a
  rodada diária passa pela mesma fila, atrás deles. A ativação de um
  CNPJ e as tabelas estão em `backend-portal-web/README.md`, seção "Situação dos
  equipamentos e carga dos laudos".

## Gráficos

Não entrou biblioteca de gráficos: `app-line-chart` desenha em SVG e suporta
escala linear e logarítmica, porque os dois casos aparecem na HU-07. Os ensaios
físico-químicos compartilham ordem de grandeza; a cromatografia não (o
nitrogênio é quatro ordens acima do acetileno) e só fica legível em log.

A paleta categórica de oito matizes foi validada para superfície clara nos
critérios de faixa de luminosidade, piso de croma, separação para daltonismo e
piso de visão normal. Como a cromatografia tem nove séries, a nona não ganha uma
matiz inventada: ela repete a primeira cor com traço tracejado. Além disso cada
série tem uma **forma de marcador** repetida na legenda, e o cruzamento do mouse
mostra todas as séries de uma vez: identidade nunca depende só da cor. As
tabelas logo abaixo de cada gráfico cumprem o papel de vista alternativa.

## Onde os dados são de demonstração

Nada disso é invenção escondida: está tudo isolado em `src/app/services/fixtures/`
e comentado no lugar de uso.

- **Equipamentos, indicadores e relatórios** não têm endpoint no AutoLAB ainda.
  Os serviços (`EquipmentsService`, `HealthService`, `ReportsService`) devolvem a
  massa com a mesma assinatura que a versão HTTP vai ter; trocar é substituir o
  corpo de cada método, sem tocar nas telas.
- **Orçamentos** falam com a API C#. No modo `lactec`, a API consulta Salesforce
  com os CNPJs autorizados no JWT; o modo `backend-lab` mantém seu adapter de
  demonstração no C#. Erros de consulta são exibidos na tela, sem fallback para
  fixtures no Angular.
- **Aceite, ordem de compra, envio de amostra e recusa** são gravados pela API C#
  no banco do portal (`QuoteDecisionService` faz os POSTs). O termo de aceite
  pela metade fica como rascunho no navegador até ser enviado ou descartado.
- **PDF da proposta** vem do Salesforce e é exibido no visualizador da própria
  tela, que também abre em tela cheia.

## O que precisa de conferência técnica

**As zonas dos triângulos de Duval 4 e 5** foram desenhadas conforme o layout das
telas, não a partir das fronteiras publicadas. As do triângulo 1 seguem as regras
conhecidas (PD, T1, T2, T3, D1, D2 e DT em função de %CH₄, %C₂H₄ e %C₂H₂). Toda a
geometria está isolada em `src/app/services/fixtures/indicadores.fixture.ts`
justamente para que o laboratório valide antes de ir para produção.

**Os valores típicos por gás da IEC 60599** (`src/app/model/fault-indication.ts`)
decidem quando a tabela "Diagnóstico" avisa que as indicações dos métodos não foram
expressivas e servem apenas de apoio. Eles foram transcritos sem a faixa e sem a
classe de equipamento a que pertencem; a norma publica faixas de percentil que
variam conforme o equipamento e o histórico da frota. A tela cita a Tabela A.1 da
IEC 60599:2015, e os valores e a tabela precisam ser conferidos pelo laboratório
antes de ir para produção.

Os valores das séries dos gráficos reproduzem o traçado das telas; os resultados
das tabelas são os números que aparecem nelas.

## Pendências conhecidas

- Sem testes automatizados para as telas novas.
- O item "Home" existe nas telas e não existe na navegação (o shell nunca teve
  essa rota).
- A tela HU004 mostra "Ensaios" na navegação em vez de "Relatórios"; as demais
  mostram "Relatórios". Ficou "Relatórios", que é o nome usado em oito das nove
  telas.
