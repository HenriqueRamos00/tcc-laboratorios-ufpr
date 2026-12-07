# PortalHexagonalApi

API em ASP.NET Core organizada em camadas seguindo a ideia de arquitetura hexagonal, com `Domain`, `Application`, `Adapters` e `Api`.

## Dependencias

- .NET SDK 10.0 ou superior
- Git
- Um terminal com acesso ao comando `dotnet`

Para conferir a versao instalada:

```bash
dotnet --version
```

O projeto usa `net10.0`, entao versoes anteriores do SDK nao devem compilar a solucao.

## Estrutura

```text
PortalHexagonalApi/
  Portal.Api/          # Entrada HTTP e configuracao de DI
  Portal.Application/  # Casos de uso e portas
  Portal.Domain/       # Entidades de dominio
  Portal.Adapters/     # Implementacoes externas/fakes das portas
```

## Como restaurar e compilar

Na pasta `backend-portal-web/`:

```bash
dotnet restore PortalHexagonalApi/PortalHexagonalApi.slnx
dotnet build PortalHexagonalApi/PortalHexagonalApi.slnx
```

## Como rodar a API

Execute o projeto `Portal.Api`:

```bash
dotnet run --project PortalHexagonalApi/Portal.Api
```

Em ambiente de desenvolvimento, a API sobe em:

```text
http://localhost:5125
```

A documentacao OpenAPI fica disponivel em:

```text
http://localhost:5125/openapi/v1.json
```

## Endpoints disponiveis

```http
GET http://localhost:5125/api/quotes?page=1&pageSize=50
GET http://localhost:5125/api/quotes/{id}
GET http://localhost:5125/api/quotes/{id}/document
GET http://localhost:5125/api/quotes/{id}/reports
GET http://localhost:5125/api/lab-results
GET http://localhost:5125/api/lab-results/{id}
GET http://localhost:5125/api/equipments?page=1&pageSize=50&status=nao-conforme
GET http://localhost:5125/api/equipments/status/counts?search=TR-0
GET http://localhost:5125/api/equipments/{id}/status
POST http://localhost:5125/api/equipments/{id}/status/refresh
POST http://localhost:5125/api/equipments/status/refresh
POST http://localhost:5125/api/equipments/status/sync
GET http://localhost:5125/api/events
POST http://localhost:5125/auth/login
GET http://localhost:5125/auth/me
```

Exemplos:

```bash
curl -i 'http://localhost:5125/api/quotes?page=2&pageSize=20' -H 'Authorization: Bearer <JWT>'
curl http://localhost:5125/api/quotes/quote-1 -H 'Authorization: Bearer <JWT>'
curl http://localhost:5125/api/lab-results
curl http://localhost:5125/api/lab-results/result-1
curl -X POST http://localhost:5125/auth/login \
  -H 'Content-Type: application/json' \
  -d '{"email":"cliente@exemplo.com","password":"senha"}'
```

### Autenticação do Portal do Cliente

Há duas fontes, selecionadas exclusivamente por `Portal__DataSource` na inicialização:

| Fonte | Autenticação | Sessão do navegador |
| --- | --- | --- |
| `backend-lab` | `BackendLab__BaseUrl` → Spring Backend Lab | Token Spring preservado; orçamentos e documentos consultados pelos adapters C# |
| `lactec` | `BackendAuth__BaseUrl` → Spring Backend Auth2 independente | JWT HS256 emitido e validado pela API C# |

`lactec` é o modo Backend Auth2. A fonte é definida na inicialização, sem seleção por
requisição ou fallback entre os serviços. Valores ausentes e desconhecidos impedem
a inicialização. As configurações da fonte inativa são ignoradas. No modo `lactec`,
os orçamentos são consultados no Salesforce com os CNPJs autorizados no JWT.
Com `Portal__UseDemoData=true`, o C# usa orçamentos de demonstração. A opção não afeta
equipamentos, ensaios nem relatórios no modo Auth, que vêm do
AutoLAB filtrados pelos mesmos CNPJs do JWT (ver [Escopo de visibilidade](#escopo-de-visibilidade)).

`POST /auth/login` é público e recebe `{ "email": "...", "password": "..." }`.
O controller chama `ILoginUseCase` → `LoginService` → `IClientAuthenticator`.
No modo `lactec`, `BackendAuthAdapter` envia a senha intacta e o email normalizado
para `/api/auth/login`, com o Bearer de serviço configurado **somente no C#**.
Não há repetição automática nem redirecionamento; o timeout é de 10 segundos.
A API recusa identidades que não sejam `CLIENTE`, tenham outro `serviceCode` ou
estejam incompletas. Administradores do Backend Auth2 administram apenas esse serviço
e não recebem acesso de administrador ao portal.

Exemplo da resposta em `lactec` (o campo `Token` mantém a inicial maiúscula):

```json
{
  "Token": "<JWT do portal>",
  "tokenType": "Bearer",
  "expiresIn": 900,
  "user": {
    "id": "42",
    "name": "Marina Costa",
    "email": "marina@empresa.com",
    "role": "CLIENTE",
    "serviceCode": "portal-web",
    "authorizations": { "companyCnpjs": ["04252011000110", "12ABC34501DE35"] }
  }
}
```

O JWT contém `iss`, `aud`, `sub` (ID), `iat`, `nbf`, `exp`, `jti`, `nome`, `email`,
`roles=CLIENTE`, `authSource=lactec`, `serviceCode` e `companyCnpjs` como array,
inclusive vazio. Não contém senha, hash, token de serviço ou IDs/nomes de empresas
inventados. O formato antigo de `user.companies` e o token Spring permanecem
inalterados em `backend-lab`.

No modo `lactec`, todas as rotas `/api/**` e `GET /auth/me` exigem
`Authorization: Bearer <JWT do portal>`. O C# verifica assinatura HS256, emissor,
audiência, validade sem tolerância extra, identidade, fonte, serviço e papel.
`GET /auth/me` devolve o mesmo `user` usando os claims, sem consultar o Backend Auth2.
Login, OpenAPI e preflight CORS são públicos. No modo `backend-lab`, `/auth/me`
retorna 501 e as consultas de orçamento e relatórios encaminham o Bearer Spring à origem.
No Compose regular, equipamentos e indicadores consultam os endpoints de cliente Spring,
encaminhando o Bearer de cada requisição. O OpenAPI descreve o Bearer quando `lactec`
está ativo.

No modo `backend-lab`, as rotas C# `/api/quotes`, `/api/quotes/{id}` e
`/api/quotes/{id}/document` adaptam, respectivamente, `GET /api/client/quotes` e suas
rotas de detalhe e documento no Spring. As três exigem um Bearer sintaticamente válido
antes de executar a consulta. Cada chamada encaminha somente o Bearer da requisição
atual; o C# não interpreta claims desse token. O Spring verifica perfil,
cliente, empresa e vínculos ativos a cada leitura. IDs continuam strings nos contratos
públicos; a origem Spring usa identificadores numéricos positivos. `opportunityId` é
uma string vazia quando não há equivalente na origem, os contatos nulos são expostos
como strings vazias. `stage` é um texto obrigatório e não vazio preparado pelo Spring;
resposta sem etapa válida no contrato de transporte resulta em 502, sem inventar progresso.

No modo `backend-lab`, a origem Spring fornece o PDF anexado ou gera a representação
do orçamento quando não há anexo. O C# apenas transporta os bytes. Falha de origem,
timeout ou resposta inválida retorna 502; 401, 403 e orçamento inexistente permanecem
distintos. Falhas nessa fonte não consultam Salesforce, fixtures ou PDFs gerados.
Lactec mantém Salesforce, documentos locais e geração de proposta existentes.

### Relatórios nas duas composições

`GET /api/reports` devolve a lista paginada em array, com `X-Total-Count`, `X-Page`
e `X-Page-Size`. O contrato inclui os metadados AutoLAB e mantém os campos de relatórios
publicados usados pelos clientes Spring. `GET /api/quotes/{id}/reports` consulta o orçamento
autorizado, devolve a conclusão e seus relatórios, ou 204 quando não há laudos.
O frontend utiliza o ID do orçamento nessa consulta, preservando IDs próprios de cada fonte.

Em `compose.yaml`, o adapter Spring consulta `/api/client/reports`, os relatórios por
orçamento e `/api/client/reports/{id}/file`. `ReportDocuments__Source=not-connected`
desliga apenas o provider AutoLAB; os documentos Spring são selecionados por
`Portal__DataSource=backend-lab`.
Em `compose.auth.yaml`, `ReportDocuments__Source=sql-server` seleciona os relatórios AutoLAB.
Não há fallback entre as duas origens.

As rotas `/api/reports/{id}/document` e `/api/reports/{id}/file` devolvem o mesmo documento
da fonte selecionada. Os IDs são opacos e devem ser reutilizados como recebidos.
`pdfAvailable` informa se o documento pode ser baixado; `hasSignedDocument` identifica
PDF assinado do AutoLAB e não é usado para declarar assinatura digital em documentos Spring.
O download mantém o PDF persistido, o nome do arquivo e `Cache-Control: no-store`.

`LabResults__Source=backend-lab` e `EquipmentRegistry__Source=backend-lab` usam os
cadastros e resultados publicados pelo Spring. Históricos e séries identificam o equipamento
pelo seu ID e consideram uma análise por execução. As datas Spring correspondem à publicação
do laudo, no fuso America/Sao_Paulo. `LaboratoryProgress__Source=not-connected`
mantém a etapa enviada pelo Spring. Os detalhes estão no
[plano do Backend Lab](../backend-lab/docs/integracao-portal-cliente.md).


A sessão dura 900 segundos por padrão. Alterações de senha, empresas, estado da
conta, serviço ou token de serviço só afetam JWTs já emitidos quando expiram.
Não há refresh token, revogação remota do JWT ou logout no servidor. Logout no
Angular remove token, perfil e papel do armazenamento local. Uma nova autenticação
é necessária após expiração; trocar a chave de assinatura invalida todas as sessões.
Os CNPJs do JWT autorizam as consultas de orçamentos do Salesforce. A filtragem
dos ensaios por empresa está disponível para as duas empresas do demo; a conexão
com o AutoLAB real permanece fora desta integração.

O Angular guarda o JWT em `localStorage` quando **Me mantenha conectado** está
marcado, ou em `sessionStorage` quando desmarcado. Nome, identidade e papel usam o
mesmo armazenamento; logout limpa ambos. A escolha vale para as duas fontes e não
estende a validade do JWT. O frontend valida o formato da resposta, validade e
perfil de cliente antes de persistir uma sessão; assinatura e autorização são
verificadas pelo backend. Angular envia Bearer apenas às
rotas protegidas da origem/caminho configurados em `API_URL`. Nome e papel vêm de
`user`; ao recarregar uma sessão `lactec`, `/auth/me` restaura a identidade. A
restauração do Backend Lab usa o seu perfil/claim `role`. O login de desenvolvimento
foi removido. Credenciais erradas não encerram outra sessão, 401 de uma rota
protegida encerra a sessão e 403 é exibido sem logout automático. Erros da API não
são substituídos por orçamentos de demonstração.

| HTTP | Significado no login |
| --- | --- |
| 400 | Dados inválidos |
| 401 | Credenciais inválidas, conta inativa ou cliente de outro serviço |
| 429 | Cinco falhas do cliente; `Retry-After` em segundos, cooldown padrão de 15 minutos |
| 502 | Origem indisponível, timeout, identidade inválida ou token de integração recusado |

O cooldown pertence à conta no Backend Auth2, não ao IP do C#. Angular mostra a
espera e desabilita novos envios sem tentar novamente sozinho. CORS expõe
`Retry-After`. Login e `/auth/me` usam `Cache-Control: no-store`; erros usam
ProblemDetails sem expor respostas internas. Senhas antigas continuam aceitas no
login; a política de composição é aplicada ao cadastro no Backend Auth2.

### Orçamentos do Salesforce por CNPJ

No modo `lactec`, com `Portal__UseDemoData=false`, a API consulta os orçamentos do
Salesforce autorizados para as empresas da sessão. Os CNPJs vêm do JWT validado;
o cliente não pode ampliar esse escopo por parâmetros, cabeçalhos ou IDs de empresas.

`GET /api/quotes` aceita `page` a partir de 1 e `pageSize` com padrão 50 e máximo 200
(ver [Paginacao](#paginacao)). Valores inválidos respondem 400. O corpo é o array da
página; `X-Total-Count`, `X-Page` e `X-Page-Size` informam o total e a página servida.
No frontend, os filtros por situação e busca valem para a página carregada.

O detalhe e o download em `/api/quotes/{id}/document` exigem um orçamento autorizado.
Orçamento de outra empresa ou identificador inexistente respondem 404. Sem CNPJs
autorizados, a lista retorna `[]` e detalhe/documento retornam 404. Alterações de
vínculos de empresas exigem novo login para atualizar a sessão.

Para usar a integração real, configure as credenciais conforme a seção
[Configuracao do Salesforce](#configuracao-do-salesforce). A configuração é validada
na inicialização quando `Portal__DataSource=lactec` e `Portal__UseDemoData=false`.
Falhas de conexão, timeout ou resposta inválida retornam 502; o portal exibe o erro.

No modo `backend-lab`, os orçamentos sempre vêm do Spring pelos adapters C#, mesmo
com `Portal__UseDemoData=true`; essa opção não seleciona fixtures nem documentos
substitutos para essa fonte. A demonstração do Salesforce e seus documentos locais
permanece restrita ao modo `lactec`.

### Demonstração com Auth2

Execute na raiz do repositório:

```bash
docker compose -f compose.auth.yaml up -d --build
```

O arquivo inicia Oracle com Auth2 e migrações Flyway, SQL Server (banco `portal`), API C#
e frontend. Abra http://localhost:4200. Configure `backend-portal-web/.env` com a conexão
do AutoLAB real e conecte-se à VPN do Lactec.

As contas, senhas iniciais, empresas, orçamentos disponíveis e opções de configuração
estão no [README do Auth2](../backend-auth2/README.md#demonstração-do-portal), junto
com as instruções de persistência e reinicialização do ambiente.

`Portal__UseDemoData` é `false` por padrão na API. No `compose.auth.yaml`, vem de
`PORTAL_USE_DEMO_DATA`, com padrão `true`, e não altera o fluxo Auth2 → JWT.
Quando habilitado em `lactec`, lista, detalhe e PDF dos orçamentos usam o escopo de
CNPJs autenticado; orçamento de outra conta retorna 404. Requisições sem JWT
continuam retornando 401. Equipamentos, laudos e relatórios vêm do AutoLAB real,
filtrados pelos mesmos CNPJs. As decisões do cliente ficam no banco `portal` local.

O C# encaminha `POST /auth/recoveries` e `POST /auth/password-resets` ao Spring no
modo `backend-lab` ou ao Auth2 no modo `lactec`. O backend escolhido envia o e-mail.
Configure `SPRING_MAIL_*` para Backend Lab ou `AUTH_MAIL_*` para Auth2, conforme o
[guia de e-mail](../README.md#e-mail-e-recuperação-de-senha).

### Configuração e execução em lactec

1. Suba o serviço independente seguindo o [README do Backend Auth2](../backend-auth2/README.md).
   Cadastre o primeiro administrador com o segredo de instalação e entre pela API
   administrativa; a documentação do contrato fica em `backend-auth2/docs/openapi.json`.
2. Crie o serviço com código `portal-web`, gere um token de serviço e crie um
   cliente ativo vinculado a esse serviço e, opcionalmente, a empresas. Confirme o
   e-mail do cliente para habilitar seu login.
3. Para usar o Salesforce real, mantenha `Portal__UseDemoData=false`, configure as
   credenciais Salesforce e exporte as variáveis abaixo no processo do C#.
4. Com o Backend Auth2 já iniciado, execute `dotnet run --project PortalHexagonalApi/Portal.Api`
   em `backend-portal-web/`. O `.env` sozinho não configura `dotnet run`.

Para `dotnet run` fora do Docker, exporte as variáveis do processo:
`Portal__DataSource=lactec`, `BackendAuth__BaseUrl=http://localhost:8081`,
`BackendAuth__ServiceCode=portal-web`, `BackendAuth__ServiceToken`,
`PortalJwt__Issuer`, `PortalJwt__Audience` e `PortalJwt__SigningKey`.
`PortalJwt__ExpirationSeconds` é opcional (900) e deve ser positivo. A chave deve
ser Base64 de pelo menos 32 bytes aleatórios, diferente de chaves do Backend Lab.
Não há credenciais ou segredo padrão. Configuração inválida impede o startup.
Os padrões públicos existem somente no Compose de demonstração independente.
O `.env` do C# é carregado pelo Compose, não pelo `dotnet run`.

Em `backend-lab`, configure `Portal__DataSource=backend-lab`,
`LabResults__Source=backend-lab`, `EquipmentRegistry__Source=backend-lab`,
`LaboratoryProgress__Source=not-connected`, `ReportDocuments__Source=not-connected`
e `BackendLab__BaseUrl` (no Compose da raiz, `BACKEND_LAB_BASE_URL`). Por exemplo,
`http://localhost:8080` fora do Docker ou `http://backend-lab:8080` no Compose integrado.

Em implantação, use HTTPS entre navegador e C# e entre C# e Backend Auth2, restrinja
o Backend Auth2 à rede dos servidores e mantenha token de serviço/chave JWT fora do
frontend e do Git. O JWT em localStorage pode ser lido por JavaScript da página;
mantenha a política de conteúdo e a proteção contra XSS na publicação. As URLs HTTP
dos exemplos servem à execução local.

### Validação

```bash
# Em backend-portal-web/
dotnet test PortalHexagonalApi/Portal.Tests/Portal.Tests.csproj
dotnet publish PortalHexagonalApi/Portal.Api/Portal.Api.csproj -c Release
# Em frontend/, com Node 24+ e Chromium
npm ci
npm test -- --watch=false
npm run build
```

Os testes HTTP cobrem as duas fontes, claims, expiração, assinatura, escopo do
serviço, `/auth/me`, falhas de integração, cooldown, CORS e OpenAPI. Os testes do
Salesforce usam HTTP simulado e cobrem múltiplas empresas, ausência de vínculos,
separação de clientes, bloqueio de detalhe/PDF fora do escopo e paginação.
O frontend cobre armazenamento/restauração, envio restrito do Bearer, logout, mensagens e
espera do login. Para um smoke real, mantenha o Backend Lab parado, use o Backend
Auth2 com Oracle e AutoLAB com SQL Server, autentique pelo C#, consulte `/auth/me` e `/api/quotes` com o
JWT e confirme 401 sem JWT e 429 após cinco senhas incorretas. Para verificar
expiração sem esperar 15 minutos, reduza `PORTAL_JWT_EXPIRATION_SECONDS` no ambiente
de teste e recrie a API.

## Configuracao do Salesforce

A API le configuracoes do Salesforce pela secao `Salesforce`, que pode vir do
`appsettings`, de variaveis de ambiente ou do arquivo `.env` usado pelo Docker
Compose.

```env
Salesforce__Url=https://login.salesforce.com
Salesforce__TokenPath=/services/oauth2/token
Salesforce__ApiVersion=v60.0
Salesforce__GrantType=client_credentials
Salesforce__ClientId=your-connected-app-client-id
Salesforce__ClientSecret=your-connected-app-client-secret
```

Essas chaves só são exigidas em `lactec` com `Portal__UseDemoData=false` (ver
[Orçamentos do Salesforce por CNPJ](#orçamentos-do-salesforce-por-cnpj)). O token OAuth é
obtido e renovado internamente pelo adapter; não há rota pública para ele.

## Conexao ao AutoLAB (SQL Server)

As fontes `LabResults`, `EquipmentRegistry`, `LaboratoryProgress` e `ReportDocuments`
aceitam `sql-server`. A integração com o AutoLAB é somente leitura e exige acesso
pela VPN do Lactec. Solicite os dados de conexão e uma credencial de leitura ao
responsável pelo AutoLAB.

As credenciais vêm do ambiente ou do `.env`, sem serem incluídas no `appsettings`
versionado. Tanto o `docker-compose.yml` deste módulo quanto o `compose.auth.yaml`
da raiz leem `backend-portal-web/.env`. O `appsettings.Development.json` usa fontes
desconectadas e não define credenciais AutoLAB:

```env
LabResults__Source=sql-server
EquipmentRegistry__Source=sql-server
LaboratoryProgress__Source=sql-server
ReportDocuments__Source=sql-server

AutoLab__Server=<servidor-e-porta-fornecidos-pelo-responsavel>
AutoLab__Database=<banco-fornecido-pelo-responsavel>
AutoLab__User=<usuario-de-leitura>
AutoLab__Password=<senha-fornecida-pelo-responsavel>
AutoLab__Encrypt=false
AutoLab__TrustServerCertificate=true
AutoLab__ReadOnlyIntent=true
AutoLab__CommandTimeoutSeconds=15
AutoLab__ConnectTimeoutSeconds=10
AutoLab__MaxPoolSize=10
AutoLab__MaxRowsPerQuery=5000
```

A configuração é validada na inicialização quando alguma fonte usa `sql-server`.
Com todas as fontes desconectadas, a seção `AutoLab` não é exigida.
`AutoLab__CommandTimeoutSeconds` e `AutoLab__MaxPoolSize` limitam o tempo das consultas
e as conexões. `AutoLab__MaxRowsPerQuery` limita o volume de cada consulta; exceder o
limite responde 502, sem truncar silenciosamente os resultados.

### Paginacao

`GET /api/quotes`, `GET /api/equipments`, `GET /api/equipments/{id}/reports`, `GET /api/reports` e
`GET /api/quotes/{id}/reports` aceitam `page` (a partir de 1)
e `pageSize` (padrao 50, maximo 200). Valor invalido responde 400 com ProblemDetails. O
corpo continua sendo o array da pagina; os cabecalhos `X-Total-Count`, `X-Page` e
`X-Page-Size` (expostos no CORS, junto com `Content-Disposition` dos downloads) dizem o
total e a pagina servida.

### Busca de equipamentos

`GET /api/equipments?search=` funciona nas duas fontes. No modo Spring, a API encaminha
o termo ao Backend Lab, que busca por trecho do número de série ou da TAG sem distinguir
maiúsculas, respeitando as empresas autorizadas antes da contagem e da paginação. O termo
é aparado, vazio significa sem filtro e o limite é de 100 caracteres; caracteres de
`LIKE` são tratados como texto literal.

No modo AutoLAB, a busca considera trechos do número de série, da identificação do
laudo ou da TAG, respeitando as empresas autorizadas. A comparação não distingue
maiúsculas; o termo é aparado, vazio significa sem filtro e mais de 100 caracteres
responde 400 (`invalid-search`). Caracteres especiais são tratados como texto literal.
`X-Total-Count` informa o total da busca. Cada equipamento encontrado vem com todos
os laudos dele disponíveis para a conta.

### PDF assinado do laudo

`GET /api/equipments/{id}/reports/{reportId}/document` devolve `application/pdf` quando
há um documento assinado disponível. O laudo deve pertencer ao equipamento informado
e estar autorizado para a conta. Equipamento ou laudo fora do escopo, ou laudo sem
PDF assinado, respondem 404. O campo `hasSignedDocument` do histórico informa a
disponibilidade do documento assinado.

### Laudos do equipamento em um arquivo

`GET /api/equipments/{id}/reports/archive` devolve `application/zip` com os PDFs
assinados dos laudos do equipamento, num arquivo chamado `laudos-<equipamento>.zip`.
Cada laudo entra na pasta do tipo de ensaio, `Cromatografia/`, `Fisico-Quimica/` ou
`Outros-Ensaios/`, com o nome `<data>_<número do laudo>.pdf`. Nome repetido recebe
sufixo numérico. O arquivo é transmitido conforme é montado, sem ficar inteiro em
memória.

O escopo é o mesmo das demais rotas: equipamento de outra empresa responde 404.
Equipamento sem análise responde 404 (`equipment-without-analysis`) e identificador
ilegível responde 400. Quando nenhum laudo do equipamento tem PDF assinado, a
resposta é 204, sem corpo. Acima de 200 laudos a resposta é 422
(`report-archive-too-large`), informando a quantidade encontrada e o máximo aceito,
porque o histórico já permite baixar laudo a laudo. Falha da fonte de documentos
responde 502 (`report-document-source-unavailable`).

### Relatorios

`GET /api/reports?quoteCode=` lista os relatórios das empresas da sessão. O filtro
opcional `quoteCode` usa o valor devolvido nesse campo pelos relatórios e apenas
restringe o conjunto já autorizado.

Cada item inclui `id` opaco, `identification`, `requestNumber`, `quoteCode`, `sampleId`,
`laboratory`, `client`, `status`, `scheduledDate`, `issueDate`, `publicationDate` e
`hasSignedDocument`. As datas usam `yyyy-MM-dd` ou `null`. `sampleName` só é preenchido
no modo Spring.

`GET /api/reports/{id}/document` baixa o documento autorizado. Documento indisponível,
identificador desconhecido ou registro de outra empresa respondem 404.

### Indicadores: tensao nominal, laudos e conformidade

`physicalChemical.nominalVoltage` informa a tensão nominal do equipamento, ou `null`.
`physicalChemical.reports` e `dissolvedGases.reports` listam os laudos do equipamento que
têm aquela seção, do mais recente para o mais antigo, como
`{ identification, date, resultLabel, conformity, title, paragraphs }`. No modo Auth o texto
vem do PDF assinado de cada laudo: `resultLabel` é a célula RESULTADO da tabela (`NORMAL`,
`Descarga elétrica`...), `title` e `paragraphs` são o bloco `LAUDO DA ANÁLISE CROMATOGRÁFICA`
ou `LAUDO DAS ANÁLISES FÍSICO-QUÍMICAS`, e `date` é a data de emissão. PDF ausente ou
ilegível deixa o laudo na lista com `resultLabel`/`title` `null` e `paragraphs` vazio. No
modo Backend Lab a lista tem um laudo só (o da análise selecionada, ou o mais recente da
seção), sem rótulo.

A tela lê da projeção local dos laudos (veja "Situação dos equipamentos e carga dos
laudos"). Laudo que ainda não está na projeção é lido do AutoLAB na hora, como antes (os
24 mais recentes, em sequência), e gravado na projeção junto com a situação do equipamento:
a segunda visita não lê PDF nenhum. Sem banco do portal, a leitura continua toda na hora.

Um protocolo pode ter **mais de um laudo** (por exemplo, um de gases e físico-química e
outro só de PCB). A tela pede ao AutoLAB todos os laudos dos protocolos das análises
mostradas (uma consulta agrupada a `vwDadosEnsaios`, sem as medições) e lê todos eles. Em
cada lista entram os laudos do protocolo que **têm aquela seção**; o laudo sem as tabelas
de RESULTADO não aparece como laudo da seção. Só quando nenhum laudo do protocolo tem a
seção lida (sem PDF, ilegível) o laudo da análise fica na lista, sem rótulo. A análise
selecionada na rota escolhe, em cada bloco, o laudo mais recente do protocolo dela que tem
a seção.

O laudo de cada análise (`identification` nas listagens e no histórico) é o de **emissão
mais recente entre os laudos do protocolo que têm item medido reconhecido**; empate de data
sai pela ordem ordinal da identificação. A ordem em que o banco devolve as linhas não
decide nada.

`conformity` vem da **cor de preenchimento da célula RESULTADO** do PDF, e não mais do
texto do rótulo: verde é `normal`, amarelo é `alerta`, vermelho é `nao-conforme`. Cor que
não é nenhuma das três (branco, cinza, outra matiz, célula sem preenchimento) guarda o
rótulo e deixa `conformity` `null`. A cor é lida do retângulo preenchido mais justo que
contém o rótulo; a matiz decide (vermelho abaixo de 15° ou a partir de 345°, amarelo de 30°
a 70°, verde de 75° a 165°) e cor com saturação abaixo de 10% não é classificação.
`conformity` de cada bloco é a do laudo selecionado na rota, ou a do mais recente da seção,
e `verdict` repete o rótulo dele. A seção que a análise selecionada não tem também usa o
laudo mais recente dela. Classificação, método e limite dos ensaios podem vir `null`/`-`.

`oilType` informa o óleo isolante do equipamento como `{ kind, reported }`, onde `reported`
é o texto do cadastro e `kind` é `mineral`, `natural-ester`, `silicone`, `unrecognized`
(o cadastro informou um tipo que não corresponde a nenhum dos anteriores) ou `not-informed`.
O cadastro ausente responde `not-informed`: o tipo nunca é presumido mineral.

O limite de cada ensaio físico-químico depende desse tipo. Quando o laboratório publica o
limite junto do resultado, ele é mantido como veio. Sem isso, só o óleo mineral recebe o
limite curado do projeto; os demais vêm com `limit` nulo e `limitAbsence` dizendo por quê:
`oil-type-without-criterion` para éster natural e silicone, que o projeto não tem critério
para avaliar, `oil-type-unrecognized` para o tipo informado e não reconhecido, e
`oil-type-not-informed` para o cadastro sem tipo.

### Situação dos equipamentos e carga dos laudos

Ler o PDF de cada laudo na hora não serve para a listagem: um cliente grande tem centenas
de equipamentos. A situação vem de uma **projeção local**, no banco do portal, alimentada
por uma carga diária e por um disparo manual por equipamento. Só existe com
`PortalStore__Source=sql-server`, `ReportDocuments__Source=sql-server` e
`LabResults__Source=sql-server` no modo `lactec`.

**Tabelas** (esquema `portal`, migração `ProjecaoDosLaudos`):

- `ReportReadings`: o controle de leitura, uma linha por **PDF assinado lido**. A chave é o
  id do arquivo assinado no AutoLAB (`SignedFileId`). Guarda id e identificação do
  relatório, CNPJ, chave do equipamento (a série, ou o protocolo quando a série vem em
  branco), data de emissão, resultado da leitura (`extraido`, `sem-secoes` ou `ilegivel`),
  versão do extrator, data da leitura e tentativas. **"Já li" é a linha existir**, inclusive
  quando nenhuma seção foi achada (`sem-secoes`: laudo de PCB e de outros ensaios sem
  tabela de RESULTADO), e esse laudo não é lido de novo. `ilegivel` é tentado de novo em dias diferentes, até 3
  tentativas, e depois para. Linha gravada por uma versão anterior do extrator é lida de novo.
- `ReportSectionResults`: filha, uma linha por seção achada (`cromatografia` ou
  `fisico-quimica`), com rótulo, conformidade, cor lida (`#RRGGBB`), título e parágrafos
  (JSON).
- `EquipmentStatuses`: uma linha por equipamento e CNPJ, com série, TAG, tipo, laudo mais
  recente, data do último laudo assinado lido que tem seção, conformidade e rótulo de cada
  seção no laudo mais recente que tem a seção, e a situação geral, que é a pior das duas
  (`nao-conforme` > `alerta` > `normal`). Entram **todos os laudos de todos os protocolos**
  do equipamento, e não um laudo por protocolo. **Laudo `sem-secoes` não decide a
  situação**: `sem-laudo` é o equipamento sem laudo assinado lido ou só com laudos sem
  seção, e `sem-classificacao` fica para o que tem seção lida mas nenhuma cor reconhecida.
  Índice por `(Cnpj, OverallStatus, LastReportDate)`.
- `LoadScopes`: o escopo da carga, uma linha por CNPJ, com `Active`, até onde a carga já
  processou (`ProcessedUntilIssueDate` e `ProcessedUntilReportId`) e `LastRunAt`.

**Rodada diária.** Um `BackgroundService` roda às 06:00 de Brasília (`ReportLoad__DailyAt`,
`ReportLoad__TimeZone`), e também na subida quando algum CNPJ ativo nunca rodou ou quando a
API subiu depois do horário sem rodada no dia. Rodada que termina com problema é tentada de
novo uma vez no mesmo dia, às 15:00 (`ReportLoad__RetryAt`); horário igual ou anterior ao da
rodada diária desliga a nova tentativa. Para cada CNPJ ativo ela lista os
equipamentos e os laudos de cada um (uma linha por laudo de cada protocolo de
`vwDadosEnsaios`, sem as medições), pede ao
AutoLAB os relatórios com PDF assinado emitidos a partir de `ProcessedUntilIssueDate` menos
**1 dia de folga**, em lotes com `TOP` (`ReportLoad__BatchSize`, 100) ordenados por emissão
e id, lê **um PDF por vez** com pausa entre eles (`ReportLoad__PauseBetweenPdfsMilliseconds`,
250) e grava a situação de cada equipamento. Relatório emitido mais de um dia antes da
marca não é revisitado. Cada rodada lê no máximo `ReportLoad__MaxPdfsPerRun` (2000) PDFs: a
primeira carga de um CNPJ se espalha por várias rodadas e retoma de onde parou, e enquanto
ela não termina só entram na projeção os equipamentos que já têm laudo lido. PDF que não
abre vira `ilegivel` e a rodada segue; depois de
`ReportLoad__MaxConsecutiveSourceFailures` (3) falhas seguidas do AutoLAB ao entregar
arquivo, a rodada deixa aquele CNPJ para o dia seguinte. `ReportLoad__Enabled=false`
desliga só o horário; a fila de atualização pedida pela tela continua.

**Fila de atualização, um equipamento por vez.** Toda leitura de PDF pedida por usuário
passa por uma fila em memória (`EquipmentRefreshQueue`), atendida por **um único
consumidor** (`EquipmentRefreshBackgroundService`). Ele tira o próximo equipamento, lê os
laudos dele em sequência, com a pausa entre PDFs
(`ReportLoad__PauseBetweenPdfsMilliseconds`), grava a situação no PortalStore, avisa e só
então pega o seguinte. A vaga (`SemaphoreSlim(1,1)`) garante que nunca há duas leituras em
paralelo. As estruturas:

- **Duas raias de equipamentos** (listas encadeadas): a da frente, dos equipamentos que
  alguém está vendo, e a de trás, da atualização geral. O consumidor esvazia a da frente
  antes de olhar a de trás.
- **Um índice por equipamento** (escopo de CNPJ do JWT + chave): a fila **não tem
  duplicata**. Pedir uma chave que já está na fila não cria outra entrada, só registra mais
  um interessado; se o pedido é da página exibida, a entrada **sobe para a frente**. Pedir
  a chave que está sendo lida agora só registra o interesse.
- **Interessados** por equipamento (o `sub` do JWT de quem pediu) e, por pessoa, o conjunto
  de equipamentos da atualização geral dela, de onde saem o progresso e a conclusão.
- **A rodada diária**, uma entrada única atrás de tudo.

Nada é cancelado, limpo ou reiniciado por um pedido novo: mudar de página várias vezes só
reordena. Equipamento que falha (AutoLAB fora, projeção que não grava, erro inesperado) é
registrado no log, avisado como falha daquele item e a fila segue. Na parada da API o
`CancellationToken` interrompe o item em leitura, que é avisado como falha. A fila vive na
memória do processo e vale para **uma instância só** da API: o que estava na fila se perde
num reinício, e a tela pede de novo ao reconectar.

A fila tem um **teto global** de equipamentos, `ReportLoad__MaxQueuedEquipment` (20000,
de 1 a 1000000, conferido na subida), contando o que espera e o que está em leitura. Com a
fila cheia, chave nova não entra; a que já está na fila continua aceitando interessado e
subindo para a frente. Um pedido que não consegue pôr **nenhum** equipamento na fila
responde **503** com o código `equipment-refresh-queue-full`; o que entra em parte responde
202 só com o que entrou.

**Um equipamento.** `POST /api/equipments/{id}/status/refresh` põe o equipamento na frente
da fila e responde **202** com `{ accepted, pending }` (`pending` são os identificadores
opacos que ficaram na fila). Ao ser atendido, lê os laudos assinados dele (os 24 de emissão
mais recente que ainda não estão na projeção, contando todos os laudos de cada protocolo,
que vêm de uma consulta agrupada a `vwDadosEnsaios` restrita aos protocolos autorizados do
equipamento) e grava a situação, dentro do escopo de CNPJ do JWT: equipamento de outra
empresa responde o mesmo 404 de equipamento inexistente. Sem a projeção neste ambiente
responde 404 com o código `equipment-status-unavailable`, e com a fila cheia responde 503
com `equipment-refresh-queue-full`. É o único pedido que **força a releitura** de quem já
tem situação.
`GET /api/equipments/{id}/status` devolve a situação, ou 204 quando o equipamento ainda não
está na projeção.

**Página exibida.** `POST /api/equipments/status/refresh`, com
`{ "ids": ["...", "..."] }` (os identificadores opacos da listagem), pede a situação dos
equipamentos que a tela está mostrando e ainda não estão na projeção. O escopo é o do JWT:
cada chave só é procurada nos CNPJs da sessão, e chave de outra empresa não acha análise
nenhuma, não grava nada e é avisada como falha só a quem pediu. Aceita de 1 a
`ReportLoad__MaxEquipmentPerBatch` (100) identificadores; fora disso responde 400 com o
código `too-many-equipment`, e identificador ilegível responde 400 com
`invalid-identifier`. A API tira do lote o que já tem situação, põe o resto **na frente da
fila**, na ordem em que veio, e responde **202** com `{ accepted, pending }` (`accepted: 0`
quer dizer que tudo já estava na projeção e não haverá aviso). Cada item confere de novo,
na hora de ser atendido, se o equipamento já ganhou situação, então a mesma página pedida
duas vezes não consulta o AutoLAB duas vezes. Com a fila cheia, `pending` traz só o que
entrou, e o lote que não põe nada responde 503 com `equipment-refresh-queue-full`.

**Atualização geral.** `POST /api/equipments/status/sync`, sem corpo, primeiro busca **só
os identificadores** dos equipamentos dos CNPJs do JWT (até
`ReportLoad__MaxCompaniesPerRefresh`, 20, CNPJs por pedido), numa consulta leve e só de
leitura a `vwDadosEnsaios`, restrita aos protocolos autorizados, agrupada pela mesma chave
da listagem, **na mesma ordem padrão da listagem** (análise mais recente primeiro, depois a
chave) e com `TOP` (`ReportLoad__MaxEquipmentPerRefresh`, 5000, limitado ainda por
`AutoLab__MaxRowsPerQuery`). Nenhum PDF é lido antes de a lista de identificadores estar na
fila. Dessa lista a API tira, numa consulta ao PortalStore, **o que já tem situação na
projeção**: só os equipamentos que faltam vão para a fila, e nenhum equipamento já
projetado gera consulta ao AutoLAB. Cada chave que falta e não está na fila entra **atrás**,
na ordem da lista; a que já está só ganha o interessado. Os itens da atualização geral
entram como "só se faltar": o consumidor confere a situação no PortalStore antes de tocar
o AutoLAB, e o que ganhou situação enquanto esperava é só avisado. A resposta é **202** com
`{ running, done, total }`, e o `total` conta **só o que entrou na fila**. Se nada falta,
não há rodada: a resposta vem com `running: false` e não haverá aviso de conclusão. Quem
pede com a fila já andando vira interessado só no que ainda falta: o que outra atualização
geral em andamento do mesmo escopo já leu não entra de novo. A leitura de cada equipamento
é a mesma do pedido de um equipamento (PDF já lido não é lido de novo). Fonte de ensaios
fora responde 502, e fila cheia sem nenhum item aceito responde 503 com
`equipment-refresh-queue-full`. `GET /api/equipments/status/sync` devolve o andamento da atualização geral de
quem pergunta (`{ running, done, total }`, `running: false` quando não há nenhuma), e é a
fonte de verdade da tela depois de trocar de página, recarregar ou reconectar. Os três
endpoints respondem 404 `equipment-status-unavailable` sem a projeção.

**Rodada diária pela mesma fila.** A rodada diária não tem vaga própria: ela entra na
**mesma fila**, como uma entrada única com a prioridade mais baixa, e é o mesmo consumidor
que a executa, quando não há equipamento esperando. Ela continua sendo a carga incremental
por CNPJ (um lote de relatórios por vez a partir da marca de progresso), porque quebrar a
carga em um item por equipamento trocaria uma consulta por lote por várias consultas por
equipamento todos os dias e perderia a marca. Para não segurar quem está na tela, a rodada
**cede a vez entre um PDF e outro**: depois de cada PDF (e entre um CNPJ e outro) o
consumidor atende tudo o que os usuários puseram na fila e só então volta à rodada. Um
pedido visível espera, no pior caso, um PDF e a pausa. Pedido que chega no meio da rodada
nunca abre uma leitura paralela.

**Avisos em tempo real.** No modo `lactec`, `GET /api/events` é um fluxo `text/event-stream`
(`TypedResults.ServerSentEvents`), autenticado pelo mesmo `Authorization: Bearer`. A
conexão guarda o `sub` e os CNPJs do JWT. No modo `backend-lab`, a situação vem da consulta
de equipamentos e `GET /api/events` responde 204 sem abrir um fluxo. Os eventos da fila em `lactec`:

- `equipamento.atualizado`, com `{ id, previous, current, row, failed }`, a cada equipamento
  concluído. Vai para **todos os inscritos que têm o CNPJ daquele equipamento no escopo** e
  para quem pediu aquele item. Item que falha sem situação gravada vai só para quem pediu.

  ```json
  {
    "id": "VFItMg",
    "previous": "normal",
    "current": "alerta",
    "row": {
      "id": "VFItMg", "serialNumber": "TR-2", "tag": "TR-2", "equipmentTag": null, "type": null,
      "location": null, "company": "EMPRESA DE ENERGIA", "identification": "LACTEC-00002/2026",
      "reportCount": 2, "mostRecentReportDate": "2026-10-01", "nameplateKnown": false,
      "status": {
        "overall": "alerta", "chromatography": { "conformity": "alerta", "resultLabel": "Atenção" },
        "physicalChemical": null, "lastReportDate": "2026-10-02",
        "updatedAt": "2026-11-10T12:00:00Z", "sortKey": "..."
      }
    },
    "failed": false
  }
  ```

  - `id` é o identificador opaco da listagem.
  - `previous` é a situação geral que o equipamento tinha na projeção **antes** desta
    gravação, ou `null` se ele ainda não estava nela. É lida na mesma operação que grava a
    situação (`SaveStatusesAsync` já carrega a linha para atualizá-la e devolve o que havia),
    sem consulta a mais ao AutoLAB nem ao banco do portal.
  - `current` é a situação geral de agora. `previous` diferente de `current` é o que move
    as contagens: menos um em `previous` (se houver), mais um em `current`. Equipamento que
    já tinha situação e foi atendido sem releitura sai com os dois iguais.
  - `row` é a linha pronta, **idêntica** à que `GET /api/equipments?status=` devolve para o
    equipamento (mesma função monta as duas), para a tela inserir sem pedir nada.
  - Item que falha sai com `failed: true` e `previous`, `current` e `row` nulos: nada foi
    gravado, então nenhuma contagem muda e a situação que ele tinha, se tinha, continua
    valendo.
- `carga.progresso`, com `{ running, done, total }`, a cada equipamento concluído da
  atualização geral de uma pessoa, só para ela.
- `carga.concluida`, com `{ status, at, done, total, reportsRead }` (`status` é `success`
  ou `failure`, este quando algum item da pessoa falhou), quando terminam os itens que
  aquela pessoa pediu na atualização geral, só para ela.

O fluxo manda um evento `ping` a cada 20 s, fecha em 30 minutos, aceita até 5 conexões por
pessoa (a sexta responde 429) e reenvia o que a conexão perdeu quando ela volta com
`Last-Event-ID`, ou manda `recarregar` quando o histórico não alcança (`RealTime__*`). O
histórico guarda 200 eventos: uma atualização geral grande passa disso, e quem reconecta
depois recebe `recarregar` e confere o estado pelo `GET`.

**Listagem.** `GET /api/equipments` devolve `status` em cada linha
(`{ overall, chromatography, physicalChemical, lastReportDate, updatedAt, sortKey }`), ou
`null` quando o equipamento ainda não está na projeção. `sortKey` é a posição da linha na
ordem da lista filtrada, num texto só: comparar dois `sortKey` como texto, em ordem
crescente, dá a mesma ordem do `?status=` (data do último laudo lido, depois data do laudo
mais recente, as duas da mais nova para a mais antiga e com a hora inteira, depois a chave
do equipamento). Existe porque as datas viajam em ano-mês-dia e dois laudos do mesmo dia
empatariam na tela; com ele, quem recebe `equipamento.atualizado` põe a linha no lugar
certo sem repetir a regra. É um valor opaco: só serve para comparar. Com `?status=` (`nao-conforme`, `alerta`,
`normal`, `sem-laudo` ou `sem-classificacao`) a página e o filtro saem de **uma consulta
local à projeção**, sem tocar o AutoLAB, e a busca vale sobre série, TAG e identificação.
Esse filtro só enxerga equipamento que já está na projeção. Valor fora da lista responde 400.

**Contagem por situação.** `GET /api/equipments/status/counts` devolve quantos equipamentos
da projeção estão em cada situação geral, sempre com as cinco chaves:

```json
{ "nao-conforme": 60, "alerta": 12, "normal": 180, "sem-laudo": 4, "sem-classificacao": 0 }
```

Sai de **uma consulta agregada** (`GROUP BY OverallStatus`) a `portal.EquipmentStatuses`,
sem tocar o AutoLAB, dentro do escopo de CNPJ do JWT. O `?search=` opcional é a mesma busca
da listagem filtrada (série, TAG e identificação, até 100 caracteres; acima disso responde
400 `invalid-search`), então cada número é o total que `?status=` devolveria com a mesma
busca. **Equipamento que ainda não está na projeção não entra em nenhuma contagem**: a soma
pode ser menor que o total da listagem sem filtro. Sem o PortalStore configurado todas as
contagens vêm zeradas, como o filtro vem vazio. Na fonte `backend-lab` responde 404
`equipment-status-unavailable`, e com o banco do portal fora do ar responde 502
`equipment-status-store-unavailable`, os mesmos tratamentos do `?status=`.

**Ativar um CNPJ.** A carga só percorre os CNPJs com `Active = 1` em `portal.LoadScopes`, e
a tabela nasce vazia. Para ativar, no banco do portal (CNPJ sem máscara):

```sql
INSERT INTO portal.LoadScopes (Cnpj, Active) VALUES ('00000000000000', 1);
```

A próxima rodada (ou a subida da API) faz a carga histórica só desse CNPJ; os demais seguem
incrementais. `UPDATE portal.LoadScopes SET Active = 0 WHERE Cnpj = '...'` tira o CNPJ da
carga sem apagar o que já foi lido. Para refazer a carga de um CNPJ do zero, zere
`ProcessedUntilIssueDate`, `ProcessedUntilReportId` e `LastRunAt` dele; os PDFs já lidos não
são lidos de novo.

Para saber quais CNPJs têm laudo assinado e podem ser ativados depois, esta consulta de
leitura roda no AutoLAB, fora da API:

```sql
SELECT REPLACE(REPLACE(REPLACE(c.cli_cadastronacional_a, '.', ''), '/', ''), '-', '') AS Cnpj,
       COUNT(*) AS LaudosAssinados,
       MAX(r.DataEmissao) AS UltimaEmissao
FROM dbo.RelatorioEmissao r
JOIN dbo.SolicitacaoServico s ON s.Oid = r.Solicitacao AND s.GCRecord IS NULL
JOIN dbo.Cliente c ON c.Oid = s.Cliente AND c.GCRecord IS NULL
WHERE r.GCRecord IS NULL AND r.PdfAssinado IS NOT NULL
GROUP BY REPLACE(REPLACE(REPLACE(c.cli_cadastronacional_a, '.', ''), '/', ''), '-', '')
ORDER BY LaudosAssinados DESC;
```

### Escopo de visibilidade

Os dados do AutoLAB e os orçamentos são visíveis somente para as empresas da sessão. O
escopo é a claim `companyCnpjs` do JWT que a própria API emitiu e validou, e não existe
outra origem: query string, corpo, rota, cabeçalho e configuração não o alteram
(`CompanyScopeResolution` só recebe o `ClaimsPrincipal`). Não há escopo "todas as
empresas".

- Sem sessão válida: 401.
- Sessão sem CNPJ, ou com qualquer valor da claim fora do formato de CNPJ: escopo vazio.
  Listas respondem 200 vazias e todo identificador responde 404. Um valor malformado
  fecha o escopo inteiro; ele não é descartado para aproveitar os demais.
- Identificador desconhecido e identificador de outra empresa respondem o mesmo 404, com
  o mesmo corpo.
- Falha da fonte responde 502; nunca vira lista vazia nem escopo maior.
- As respostas de equipamentos, indicadores, relatórios e orçamentos saem com
  `Cache-Control: no-store`, e o CNPJ não é devolvido em corpo, cabeçalho ou log (nas
  consultas ele viaja como parâmetro).

Os orçamentos consultados no Salesforce seguem o mesmo escopo de empresas da sessão.
Documento, relatórios do orçamento e etapa do laboratório partem sempre do orçamento
já autorizado.

### Banco do portal (decisões do cliente)

O AutoLAB e a Salesforce são somente leitura para o portal. O que o cliente decide no portal
fica no banco próprio `portal`, num SQL Server em contêiner:

- **Serviço:** `portal-sqlserver`, no `docker-compose.yml` deste diretório, com volume
  `portal-sqlserver-data` e porta `127.0.0.1:${PORTAL_SQLSERVER_PORT:-1434}` para inspeção.
  A senha de SA vem de `PORTAL_SQLSERVER_SA_PASSWORD` no `.env`.
- **Criação:** a API aplica as migrações do EF Core ao subir (`PortalStore__Source=sql-server`)
  e cria o banco e o esquema `portal` se não existirem. As migrações ficam em
  `Portal.Adapters/PortalStore/Migrations`; para gerar uma nova:
  `dotnet ef migrations add <Nome> --project Portal.Adapters --startup-project Portal.Adapters --context PortalStoreDbContext --output-dir PortalStore/Migrations`.
- **Tabelas:** `portal.ClientDecisions` (orçamento, tipo, autor e horário; índice único por
  orçamento e vaga, uma para aceite/ordem de compra/recusa e outra para o envio da amostra),
  `portal.AcceptanceTerms` (termo de aceite), `portal.AcceptanceInvoiceEmails` (e-mails para
  envio da NFS-e, um por linha: termo, posição e endereço, com índice único por termo e
  endereço), `portal.PurchaseOrders` (PDF, nome, tamanho e SHA-256) e `portal.Rejections`
  (justificativa).
- **Migrações:** `CriarBancoDoPortal` cria as tabelas das decisões e `ProjecaoDosLaudos`
  empilha as quatro tabelas da projeção dos laudos (veja "Situação dos equipamentos e carga
  dos laudos"), sem tocar nas anteriores: um banco que já guarda decisões é atualizado na
  subida, sem recriar o volume. O EF Core recusa `Migrate` quando o modelo tem mudança sem
  migração, então toda mudança de esquema daqui em diante vem com a migração gerada pelo
  `dotnet ef`.
- **Rotas** (só no modo `lactec`, com o cliente logado):
  `POST /api/quotes/{id}/acceptance` (JSON do termo), `POST /api/quotes/{id}/purchase-order`
  (multipart, campo `file`, PDF de até 10 MB), `POST /api/quotes/{id}/sample-shipment` e
  `POST /api/quotes/{id}/rejection` (`{ "justification": "..." }`, até 2000 caracteres).
  Respondem 201 com a decisão, 404 quando o orçamento não é da empresa do cliente, 409 quando
  a etapa não aceita a decisão ou ela já existe, e 501 sem banco do portal configurado.
- **E-mails de NFS-e no termo:** `billing.invoiceEmails` é uma lista de 2 a 5 endereços, cada
  um com até 254 caracteres ASCII, sem repetição (a comparação ignora maiúsculas). O servidor
  não separa endereços de um texto só: fora da regra, responde 400 nomeando o campo
  (`billing.invoiceEmails` ou `billing.invoiceEmails[posição]`).
- **Regras:** aceitar, enviar ordem de compra ou recusar só com proposta pronta (a partir da
  negociação) e antes de "aprovado pelo cliente"; confirmar o envio da amostra só em
  "aprovado pelo cliente". A etapa considerada é a mais avançada entre a comercial, a do
  laboratório e as decisões já gravadas. `GET /api/quotes` e `GET /api/quotes/{id}` devolvem a
  decisão mais recente em `clientDecision`.
- **Em produção:** use um login próprio do banco `portal`, em vez de `sa`.

## Limitações conhecidas e trabalho futuro

- **A carga dos laudos vale para uma instância da API.** A vaga única e a lista de
  interessados ficam na memória do processo, como o canal de avisos. Com mais de uma
  instância, cada uma teria a sua vaga; o caminho é um bloqueio no banco do portal
  (`sp_getapplock` com dono `Session` e `@LockTimeout = 0`) e um canal compartilhado.
- **Equipamento testado por dois CNPJs do mesmo cliente** tem uma linha de situação por
  CNPJ, e aparece duas vezes no filtro por situação.

- **Aceite e recusa de proposta não voltam ao Salesforce.** A integração com o Salesforce é
  somente leitura. Aceite, recusa, ordem de compra e confirmação de envio de amostra ficam
  no banco do portal (veja "Banco do portal"), e o comercial ainda não os recebe. Levar essas
  decisões à Salesforce (ou ao serviço que o representar) é trabalho futuro.
- Filtro por situação e busca da listagem de orçamentos valem para a página carregada,
  como nas demais listas; filtrar no Salesforce é trabalho futuro.

## Como rodar com Docker

Crie um arquivo `.env` a partir do exemplo e suba o Compose:

```bash
cp .env.example .env
docker compose up --build
```

Por padrao, a API fica disponivel em:

```text
http://localhost:5125
```
