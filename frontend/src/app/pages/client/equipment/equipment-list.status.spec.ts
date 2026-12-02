import {
  HttpEventType,
  provideHttpClient,
  withInterceptors,
  type HttpDownloadProgressEvent,
} from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
  type TestRequest,
} from '@angular/common/http/testing';
import { type ComponentFixture, fakeAsync, TestBed, tick } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { JwtHelperService } from '@auth0/angular-jwt';

import {
  PAGE_SIZE_WITHOUT_SCROLL_AREA,
  renderMeasuredTable,
} from '@shared/components/data-table/data-table.spec-util';

import { API_URL } from '@/app/environment/env';
import { clientToken } from '@/app/model/client-session.spec-util';
import {
  EQUIPMENT_STATUS_LABEL,
  type Equipment,
  type EquipmentOverallStatus,
  type EquipmentRefreshedNotice,
  type EquipmentStatus,
  type EquipmentSyncState,
} from '@/app/model/equipment';
import { LS_TOKEN } from '@/app/services/login.service';
import { RECONNECTION_WAIT_MS } from '@/app/services/server-events';

import {
  EquipmentListComponent,
  SEARCH_DEBOUNCE_MS,
  STATUS_COUNT_REFRESH_MS,
} from './equipment-list.component';
import { NO_STATUS_COUNTS, StatusCountsStub } from './equipment-status-counts.spec-util';

const LIST_URL = `${API_URL}/api/equipments`;
const EVENTS_URL = `${API_URL}/api/events`;
const BATCH_URL = `${LIST_URL}/status/refresh`;
const SYNC_URL = `${LIST_URL}/status/sync`;
const FIRST_PAGE = `${LIST_URL}?page=1&pageSize=${PAGE_SIZE_WITHOUT_SCROLL_AREA}`;
const SECOND_PAGE = `${LIST_URL}?page=2&pageSize=${PAGE_SIZE_WITHOUT_SCROLL_AREA}`;
const STATUS_COLUMN = 4;
const ONE_HOUR_MS = 3_600_000;

const PARADO: EquipmentSyncState = { running: false, done: 0, total: 0 };

const NAO_CONFORME: EquipmentStatus = {
  overall: 'nao-conforme',
  chromatography: { conformity: 'nao-conforme', resultLabel: 'Descarga elétrica' },
  physicalChemical: null,
  lastReportDate: '2026-09-24',
  updatedAt: '2026-11-10T09:00:00Z',
  sortKey: '50',
};

const NORMAL: EquipmentStatus = { ...NAO_CONFORME, overall: 'normal', chromatography: null };

function alerta(sortKey: string): EquipmentStatus {
  return { ...NAO_CONFORME, overall: 'alerta', chromatography: null, sortKey };
}

function aviso(
  id: string,
  status: EquipmentStatus | null,
  previous: EquipmentOverallStatus | null = null,
): EquipmentRefreshedNotice {
  return {
    id,
    previous,
    current: status?.overall ?? null,
    row: status ? equipamento(id, id, status) : null,
    failed: status === null,
  };
}

function equipamento(id: string, serialNumber: string, status?: EquipmentStatus | null): Equipment {
  return {
    id,
    serialNumber,
    tag: serialNumber,
    equipmentTag: null,
    type: 'TRANSFORMADOR',
    location: null,
    company: 'EMPRESA DE ENERGIA',
    identification: 'LACTEC-02272/2026',
    reportCount: 1,
    mostRecentReportDate: '2026-06-23',
    nameplateKnown: true,
    ...(status === undefined ? {} : { status }),
  };
}

const LIST: Equipment[] = [
  equipamento('QQ', '571289'),
  equipamento('Qg', '884120'),
  equipamento('Qw', '990001'),
];

const SEM_PROJECAO: Equipment[] = [
  equipamento('QQ', '571289', NAO_CONFORME),
  equipamento('Qg', '884120', null),
  equipamento('Qw', '990001', null),
];

const LIDOS: Equipment[] = [
  equipamento('QQ', '571289', NAO_CONFORME),
  equipamento('Qg', '884120', NORMAL),
  equipamento('Qw', '990001', NORMAL),
];

type Tela = ComponentFixture<EquipmentListComponent>;

let montadas: Equipment[] = [];
let totalMontado = 0;
let contagens = new StatusCountsStub();

beforeEach(() => {
  contagens = new StatusCountsStub();
});

class Canal {
  private texto = '';

  constructor(readonly pedido: TestRequest) {}

  enviar(nome: string, dados: unknown = null, id: number | null = null): void {
    const identificador = id === null ? '' : `id: ${id}\n`;
    const corpo = dados === null ? '' : JSON.stringify(dados);

    this.texto += `${identificador}event: ${nome}\ndata: ${corpo}\n\n`;
    this.pedido.event({
      type: HttpEventType.DownloadProgress,
      loaded: this.texto.length,
      partialText: this.texto,
    } as HttpDownloadProgressEvent);
  }
}

function montar(
  rows: Equipment[] = LIST,
  total = rows.length,
  source: 'lactec' | 'backend-lab' = 'lactec',
): Tela {
  TestBed.configureTestingModule({
    providers: [
      provideRouter([]),
      provideHttpClient(withInterceptors([contagens.interceptor])),
      provideHttpClientTesting(),
      { provide: JwtHelperService, useFactory: () => new JwtHelperService() },
    ],
  });

  montadas = rows;
  totalMontado = total;

  const fixture = TestBed.createComponent(EquipmentListComponent);
  const previousToken = localStorage.getItem(LS_TOKEN);
  localStorage.setItem(LS_TOKEN, clientToken(source));
  fixture.componentRef.onDestroy(() => {
    if (previousToken === null) localStorage.removeItem(LS_TOKEN);
    else localStorage.setItem(LS_TOKEN, previousToken);
  });
  renderMeasuredTable(fixture);
  TestBed.inject(HttpTestingController)
    .expectOne(FIRST_PAGE)
    .flush(rows, { headers: { 'X-Total-Count': String(total) } });
  fixture.detectChanges();
  return fixture;
}

function conectar(fixture: Tela, estado: EquipmentSyncState = PARADO): Canal {
  const http = TestBed.inject(HttpTestingController);
  const canal = new Canal(http.expectOne(EVENTS_URL));

  canal.enviar('ping');
  estadoPedido(http).flush(estado);
  http.expectOne(FIRST_PAGE).flush(montadas, { headers: { 'X-Total-Count': String(totalMontado) } });
  fixture.detectChanges();
  return canal;
}

function estadoPedido(http: HttpTestingController): TestRequest {
  return http.expectOne((pedido) => pedido.url === SYNC_URL && pedido.method === 'GET');
}

function pedidoGeral(http: HttpTestingController): TestRequest {
  return http.expectOne((pedido) => pedido.url === SYNC_URL && pedido.method === 'POST');
}

function aceitar(pedido: TestRequest, pending: readonly string[] = pedido.request.body.ids): void {
  pedido.flush({ accepted: pending.length, pending }, { status: 202, statusText: 'Accepted' });
}

function situacoes(fixture: Tela): string[] {
  const tela: HTMLElement = fixture.nativeElement;
  return Array.from(tela.querySelectorAll('tbody tr[data-row]')).map((linha) => {
    const celula = linha.querySelectorAll('td')[STATUS_COLUMN].cloneNode(true) as HTMLElement;
    celula.querySelectorAll('mat-icon, .sr-only').forEach((oculto) => oculto.remove());
    return celula.textContent?.replace(/\s+/g, ' ').trim() ?? '';
  });
}

function botao(fixture: Tela, linha: number): HTMLButtonElement | null {
  const tela: HTMLElement = fixture.nativeElement;
  return tela.querySelectorAll('tbody tr[data-row]')[linha].querySelector('app-equipment-status button');
}

function clicar(fixture: Tela, linha: number): void {
  botao(fixture, linha)?.click();
  fixture.detectChanges();
}

function atualizacaoDe(equipment: Equipment): string {
  return `${LIST_URL}/${equipment.id}/status/refresh`;
}

function botoesDeSituacao(fixture: Tela): HTMLButtonElement[] {
  return Array.from(
    (fixture.nativeElement as HTMLElement).querySelectorAll<HTMLButtonElement>(
      '[data-tour="equipamentos-situacao"] button',
    ),
  );
}

function botaoDeSituacao(fixture: Tela, situacao: EquipmentOverallStatus | null): HTMLButtonElement {
  const rotulo = situacao ? EQUIPMENT_STATUS_LABEL[situacao] : 'Todos';

  return botoesDeSituacao(fixture).find((opcao) =>
    opcao.getAttribute('aria-label')?.startsWith(`${rotulo}:`),
  ) as HTMLButtonElement;
}

function escolherSituacao(fixture: Tela, situacao: EquipmentOverallStatus | null): void {
  botaoDeSituacao(fixture, situacao).click();
  renderMeasuredTable(fixture);
}

function nomesDosBotoesDeSituacao(fixture: Tela): (string | null)[] {
  return botoesDeSituacao(fixture).map((opcao) => opcao.getAttribute('aria-label'));
}

function situacaoApertada(fixture: Tela): (string | null)[] {
  return botoesDeSituacao(fixture)
    .filter((opcao) => opcao.getAttribute('aria-pressed') === 'true')
    .map((opcao) => opcao.getAttribute('aria-label'));
}

function botaoDoTitulo(fixture: Tela): HTMLButtonElement | null {
  return (fixture.nativeElement as HTMLElement).querySelector(
    'app-page-header [data-tour="equipamentos-atualizar"]',
  );
}

function textoDoBotaoDoTitulo(fixture: Tela): string {
  const copia = botaoDoTitulo(fixture)?.cloneNode(true) as HTMLElement;
  copia.querySelector('mat-icon')?.remove();
  return copia.textContent?.trim() ?? '';
}

function series(fixture: Tela): string[] {
  return Array.from(
    (fixture.nativeElement as HTMLElement).querySelectorAll('tbody tr[data-row]'),
  ).map((linha) => linha.querySelector('td')?.textContent?.trim() ?? '');
}

function linhas(fixture: Tela): Element[] {
  return Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('tbody tr[data-row]'));
}

function faixa(fixture: Tela): string {
  return (
    (fixture.nativeElement as HTMLElement)
      .querySelector('app-pagination [aria-live]')
      ?.textContent?.trim() ?? ''
  );
}

function paginas(fixture: Tela): string[] {
  return Array.from(
    (fixture.nativeElement as HTMLElement).querySelectorAll('app-pagination button'),
  )
    .map((opcao) => opcao.textContent?.trim() ?? '')
    .filter((texto) => /^\d+$/.test(texto));
}

function escolherTamanho(fixture: Tela, tamanho: string): void {
  const seletor = (fixture.nativeElement as HTMLElement).querySelector(
    'app-pagination select',
  ) as HTMLSelectElement;

  seletor.value = tamanho;
  seletor.dispatchEvent(new Event('change'));
  renderMeasuredTable(fixture);
}

function irParaAProximaPagina(fixture: Tela): void {
  const proximo = Array.from(
    (fixture.nativeElement as HTMLElement).querySelectorAll('app-pagination button'),
  ).find((opcao) => opcao.textContent?.includes('Próximo')) as HTMLButtonElement;
  proximo.click();
  renderMeasuredTable(fixture);
}

describe('EquipmentListComponent: situação pelos laudos', () => {
  it('mostra o rótulo onde há dado e o botão Atualizar onde não há', fakeAsync(() => {
    const fixture = montar([equipamento('QQ', '571289', NAO_CONFORME), LIST[1], LIST[2]]);

    expect(situacoes(fixture)).toEqual(['Não conforme', 'Atualizar', 'Atualizar']);
    expect(botao(fixture, 0)).toBeNull();
    expect(botao(fixture, 1)).not.toBeNull();
    fixture.destroy();
  }));

  it('lista sem o campo de situação não abre o canal de avisos nem pede nada', fakeAsync(() => {
    const fixture = montar();

    expect(situacoes(fixture)).toEqual(['Atualizar', 'Atualizar', 'Atualizar']);
    TestBed.inject(HttpTestingController).verify();
  }));

  it('clicar em Atualizar põe o equipamento na fila e a linha troca com o evento dele', fakeAsync(() => {
    const fixture = montar();
    const http = TestBed.inject(HttpTestingController);

    clicar(fixture, 1);

    const pedido = http.expectOne(atualizacaoDe(LIST[1]));
    expect(pedido.request.method).toBe('POST');
    expect(situacoes(fixture)).toEqual(['Atualizar', 'Atualizando', 'Atualizar']);
    expect(botao(fixture, 1)?.disabled).toBeTrue();
    expect(botao(fixture, 1)?.getAttribute('aria-busy')).toBe('true');

    aceitar(pedido, ['Qg']);
    const canal = conectar(fixture);

    expect(situacoes(fixture)).toEqual(['Atualizar', 'Atualizando', 'Atualizar']);

    canal.enviar('equipamento.atualizado', aviso('Qg', NAO_CONFORME), 1);
    fixture.detectChanges();

    expect(situacoes(fixture)).toEqual(['Atualizar', 'Não conforme', 'Atualizar']);
    http.verify();
    fixture.destroy();
  }));

  it('um segundo clique na mesma linha não abre outro pedido', fakeAsync(() => {
    const fixture = montar();
    const http = TestBed.inject(HttpTestingController);

    clicar(fixture, 0);
    clicar(fixture, 0);

    expect(http.match(atualizacaoDe(LIST[0])).length).toBe(1);
    expect(http.match(EVENTS_URL).length).toBe(1);
    fixture.destroy();
  }));

  it('cada linha troca só com o evento do próprio equipamento', fakeAsync(() => {
    const fixture = montar();
    const http = TestBed.inject(HttpTestingController);

    clicar(fixture, 0);
    aceitar(http.expectOne(atualizacaoDe(LIST[0])), ['QQ']);
    clicar(fixture, 1);
    aceitar(http.expectOne(atualizacaoDe(LIST[1])), ['Qg']);
    const canal = conectar(fixture);

    canal.enviar('equipamento.atualizado', aviso('ZZ', NORMAL), 1);
    fixture.detectChanges();

    expect(situacoes(fixture)).toEqual(['Atualizando', 'Atualizando', 'Atualizar']);

    canal.enviar('equipamento.atualizado', aviso('Qg', NORMAL), 2);
    fixture.detectChanges();

    expect(situacoes(fixture)).toEqual(['Atualizando', 'Normal', 'Atualizar']);

    canal.enviar('equipamento.atualizado', aviso('QQ', NAO_CONFORME), 3);
    fixture.detectChanges();

    expect(situacoes(fixture)).toEqual(['Não conforme', 'Normal', 'Atualizar']);
    http.verify();
    fixture.destroy();
  }));

  it('equipamento que falha na fila devolve o botão e diz que não deu', fakeAsync(() => {
    const fixture = montar();
    const http = TestBed.inject(HttpTestingController);

    clicar(fixture, 2);
    aceitar(http.expectOne(atualizacaoDe(LIST[2])), ['Qw']);
    const canal = conectar(fixture);

    canal.enviar('equipamento.atualizado', aviso('Qw', null), 1);
    fixture.detectChanges();

    expect(botao(fixture, 2)?.disabled).toBeFalse();
    expect(
      (fixture.nativeElement as HTMLElement).querySelector('app-equipment-status [role="alert"]')?.textContent,
    ).toContain('Não foi possível atualizar a situação de 990001');
    expect(situacoes(fixture)).toEqual(['Atualizar', 'Atualizar', 'Tentar de novo']);

    clicar(fixture, 2);

    expect(situacoes(fixture)[2]).toBe('Atualizando');
    http.expectOne(atualizacaoDe(LIST[2]));
    fixture.destroy();
  }));

  it('falha no pedido devolve o botão e diz que não deu', fakeAsync(() => {
    const fixture = montar();

    clicar(fixture, 2);
    TestBed.inject(HttpTestingController)
      .expectOne(atualizacaoDe(LIST[2]))
      .flush({ code: 'lab-test-source-unavailable' }, { status: 502, statusText: 'Bad Gateway' });
    fixture.detectChanges();

    expect(botao(fixture, 2)?.disabled).toBeFalse();
    expect(situacoes(fixture)[2]).toBe('Tentar de novo');
    expect(situacoes(fixture)[0]).toBe('Atualizar');
    fixture.destroy();
  }));

  it('onde o ambiente não tem a projeção dos laudos, recolhe os botões e fecha o canal', fakeAsync(() => {
    const fixture = montar();
    const http = TestBed.inject(HttpTestingController);

    clicar(fixture, 0);
    const avisos = http.expectOne(EVENTS_URL);
    http
      .expectOne(atualizacaoDe(LIST[0]))
      .flush({ code: 'equipment-status-unavailable' }, { status: 404, statusText: 'Not Found' });
    fixture.detectChanges();

    expect((fixture.nativeElement as HTMLElement).querySelector('app-equipment-status button')).toBeNull();
    expect(situacoes(fixture)[1]).toContain('Dados não disponíveis');
    expect(botaoDoTitulo(fixture)).toBeNull();
    expect(avisos.cancelled).toBeTrue();
    http.verify();
  }));

  it('o filtro de situação vai ao servidor na primeira página e some ao escolher Todos', fakeAsync(() => {
    const fixture = montar(LIST, 120);
    const http = TestBed.inject(HttpTestingController);

    escolherSituacao(fixture, 'nao-conforme');

    http
      .expectOne(`${FIRST_PAGE}&status=nao-conforme`)
      .flush([equipamento('QQ', '571289', NAO_CONFORME)], { headers: { 'X-Total-Count': '1' } });
    fixture.detectChanges();

    expect(situacoes(fixture)).toEqual(['Não conforme']);

    escolherSituacao(fixture, null);

    const semFiltro = http.expectOne(FIRST_PAGE);
    expect(semFiltro.request.params.has('status')).toBeFalse();
    semFiltro.flush(LIST, { headers: { 'X-Total-Count': '3' } });
    http.expectOne(EVENTS_URL);
    http.verify();
    fixture.destroy();
  }));

  it('oferece as situações na ordem de gravidade, e filtro sem resultado explica o porquê', fakeAsync(() => {
    const fixture = montar();
    const tela: HTMLElement = fixture.nativeElement;

    expect(tela.querySelector('[data-tour="equipamentos-situacao"] select')).toBeNull();
    expect(nomesDosBotoesDeSituacao(fixture)).toEqual([
      'Todos: 3 equipamentos',
      'Não conforme: 0 equipamentos',
      'Alerta: 0 equipamentos',
      'Normal: 0 equipamentos',
      'Sem resultado: 0 equipamentos',
    ]);

    escolherSituacao(fixture, 'sem-laudo');
    TestBed.inject(HttpTestingController)
      .expectOne(`${FIRST_PAGE}&status=sem-laudo`)
      .flush([], { headers: { 'X-Total-Count': '0' } });
    fixture.detectChanges();

    expect(tela.querySelector('tbody')?.textContent)
      .toContain('Só entram neste filtro os equipamentos que já tiveram os laudos lidos');
  }));
});

describe('EquipmentListComponent: fila da página exibida', () => {
  it('pede de imediato, num único lote, os visíveis sem situação e troca linha a linha', fakeAsync(() => {
    const fixture = montar(SEM_PROJECAO);
    const http = TestBed.inject(HttpTestingController);

    const lote = http.expectOne(BATCH_URL);
    expect(lote.request.method).toBe('POST');
    expect(lote.request.body).toEqual({ ids: ['Qg', 'Qw'] });
    fixture.detectChanges();

    expect(situacoes(fixture)).toEqual(['Não conforme', 'Atualizando', 'Atualizando']);
    expect(botao(fixture, 1)?.disabled).toBeTrue();
    expect(botao(fixture, 1)?.getAttribute('aria-busy')).toBe('true');

    aceitar(lote);
    const canal = conectar(fixture);
    const conferido = http.expectOne(BATCH_URL);
    expect(conferido.request.body).toEqual({ ids: ['Qg', 'Qw'] });
    aceitar(conferido);
    fixture.detectChanges();

    expect(situacoes(fixture)).toEqual(['Não conforme', 'Atualizando', 'Atualizando']);

    canal.enviar('equipamento.atualizado', aviso('Qg', NORMAL), 1);
    fixture.detectChanges();

    expect(situacoes(fixture)).toEqual(['Não conforme', 'Normal', 'Atualizando']);

    canal.enviar('equipamento.atualizado', aviso('Qw', null), 2);
    fixture.detectChanges();

    expect(situacoes(fixture)).toEqual(['Não conforme', 'Normal', 'Tentar de novo']);
    http.expectNone(FIRST_PAGE);
    http.expectNone(BATCH_URL);
    http.verify();
    fixture.destroy();
  }));

  it('linha sem o campo de situação não entra no lote, e lista toda lida não pede nada', fakeAsync(() => {
    const fixture = montar([SEM_PROJECAO[0], equipamento('Qg', '884120'), equipamento('Qw', '990001', NORMAL)]);
    const http = TestBed.inject(HttpTestingController);

    conectar(fixture);

    expect(situacoes(fixture)).toEqual(['Não conforme', 'Atualizar', 'Normal']);
    http.verify();
    fixture.destroy();
  }));

  it('sem teto de tempo: a linha segue atualizando até o evento dela chegar', fakeAsync(() => {
    const fixture = montar(SEM_PROJECAO);
    const http = TestBed.inject(HttpTestingController);

    aceitar(http.expectOne(BATCH_URL));
    const canal = conectar(fixture);
    aceitar(http.expectOne(BATCH_URL));
    tick(ONE_HOUR_MS);
    fixture.detectChanges();

    expect(situacoes(fixture)).toEqual(['Não conforme', 'Atualizando', 'Atualizando']);
    expect(canal.pedido.cancelled).toBeFalse();
    http.verify();

    canal.enviar('equipamento.atualizado', aviso('Qw', NORMAL), 1);
    fixture.detectChanges();

    expect(situacoes(fixture)).toEqual(['Não conforme', 'Atualizando', 'Normal']);
    fixture.destroy();
  }));

  it('o que o servidor diz que já tem situação recarrega a página uma vez, sem pedir de novo', fakeAsync(() => {
    const fixture = montar(SEM_PROJECAO);
    const http = TestBed.inject(HttpTestingController);

    http.expectOne(EVENTS_URL);
    aceitar(http.expectOne(BATCH_URL), ['Qw']);
    http
      .expectOne(FIRST_PAGE)
      .flush([SEM_PROJECAO[0], equipamento('Qg', '884120', NORMAL), SEM_PROJECAO[2]], {
        headers: { 'X-Total-Count': '3' },
      });
    fixture.detectChanges();

    expect(situacoes(fixture)).toEqual(['Não conforme', 'Normal', 'Atualizando']);
    http.verify();
    fixture.destroy();
  }));

  it('mudar de filtro e voltar pede de novo a página, sem abrir outro canal', fakeAsync(() => {
    const fixture = montar(SEM_PROJECAO);
    const http = TestBed.inject(HttpTestingController);

    aceitar(http.expectOne(BATCH_URL));
    conectar(fixture);
    aceitar(http.expectOne(BATCH_URL));
    escolherSituacao(fixture, 'normal');
    http.expectOne(`${FIRST_PAGE}&status=normal`).flush([], { headers: { 'X-Total-Count': '0' } });
    http.expectNone(BATCH_URL);
    escolherSituacao(fixture, null);
    http.expectOne(FIRST_PAGE).flush(SEM_PROJECAO, { headers: { 'X-Total-Count': '3' } });
    fixture.detectChanges();

    expect(http.expectOne(BATCH_URL).request.body).toEqual({ ids: ['Qg', 'Qw'] });
    expect(situacoes(fixture)).toEqual(['Não conforme', 'Atualizando', 'Atualizando']);
    http.verify();
    fixture.destroy();
  }));

  it('quando a conexão cai, reconecta de onde parou e o estado do servidor é a fonte de verdade', fakeAsync(() => {
    const fixture = montar(SEM_PROJECAO);
    const http = TestBed.inject(HttpTestingController);

    aceitar(http.expectOne(BATCH_URL));
    const canal = conectar(fixture);
    aceitar(http.expectOne(BATCH_URL));
    canal.enviar('equipamento.atualizado', aviso('ZZ', NORMAL), 7);
    canal.pedido.error(new ProgressEvent('error'));
    http.expectNone(EVENTS_URL);
    tick(RECONNECTION_WAIT_MS);

    const reaberto = new Canal(http.expectOne(EVENTS_URL));
    expect(reaberto.pedido.request.headers.get('Last-Event-ID')).toBe('7');

    reaberto.enviar('ping');
    estadoPedido(http).flush({ running: true, done: 7, total: 10 });
    http
      .expectOne(FIRST_PAGE)
      .flush([SEM_PROJECAO[0], equipamento('Qg', '884120', NORMAL), SEM_PROJECAO[2]], {
        headers: { 'X-Total-Count': '3' },
      });
    fixture.detectChanges();

    expect(textoDoBotaoDoTitulo(fixture)).toBe('Atualizando… 7 de 10');
    expect(botaoDoTitulo(fixture)?.disabled).toBeTrue();
    expect(http.expectOne(BATCH_URL).request.body).toEqual({ ids: ['Qw'] });
    expect(situacoes(fixture)).toEqual(['Não conforme', 'Normal', 'Atualizando']);
    http.verify();
    fixture.destroy();
  }));

  it('aviso de recarregar confere o estado e pede a página de novo', fakeAsync(() => {
    const fixture = montar(SEM_PROJECAO);
    const http = TestBed.inject(HttpTestingController);
    aceitar(http.expectOne(BATCH_URL));
    const canal = conectar(fixture, { running: true, done: 1, total: 4 });

    aceitar(http.expectOne(BATCH_URL));
    canal.enviar('recarregar');
    estadoPedido(http).flush(PARADO);
    http
      .expectOne(FIRST_PAGE)
      .flush(
        [SEM_PROJECAO[0], equipamento('Qg', '884120', NORMAL), equipamento('Qw', '990001', NORMAL)],
        { headers: { 'X-Total-Count': '3' } },
      );
    fixture.detectChanges();

    expect(textoDoBotaoDoTitulo(fixture)).toBe('Atualizar');
    expect(situacoes(fixture)).toEqual(['Não conforme', 'Normal', 'Normal']);
    http.verify();
    fixture.destroy();
  }));

  it('onde o ambiente não tem a projeção, recolhe os botões das linhas e o do título', fakeAsync(() => {
    const fixture = montar(SEM_PROJECAO);
    const http = TestBed.inject(HttpTestingController);
    const canal = new Canal(http.expectOne(EVENTS_URL));

    http.expectOne(BATCH_URL).flush(
      { code: 'equipment-status-unavailable' },
      { status: 404, statusText: 'Not Found' },
    );
    fixture.detectChanges();

    expect((fixture.nativeElement as HTMLElement).querySelector('app-equipment-status button')).toBeNull();
    expect(situacoes(fixture)[1]).toContain('Dados não disponíveis');
    expect(botaoDoTitulo(fixture)).toBeNull();
    expect(canal.pedido.cancelled).toBeTrue();
    http.verify();
  }));

  it('falha no lote devolve o botão das linhas, sem pedir de novo sozinho', fakeAsync(() => {
    const fixture = montar(SEM_PROJECAO);
    const http = TestBed.inject(HttpTestingController);

    http.expectOne(EVENTS_URL);
    http.expectOne(BATCH_URL).flush({ code: 'falha' }, { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();

    expect(situacoes(fixture)).toEqual(['Não conforme', 'Atualizar', 'Atualizar']);
    expect(botao(fixture, 1)?.disabled).toBeFalse();
    http.verify();
    fixture.destroy();
  }));

  it('fila cheia no servidor devolve o botão das linhas', fakeAsync(() => {
    const fixture = montar(SEM_PROJECAO);
    const http = TestBed.inject(HttpTestingController);

    http.expectOne(EVENTS_URL);
    http
      .expectOne(BATCH_URL)
      .flush({ code: 'equipment-refresh-queue-full' }, { status: 503, statusText: 'Service Unavailable' });
    fixture.detectChanges();

    expect(situacoes(fixture)).toEqual(['Não conforme', 'Atualizar', 'Atualizar']);
    expect(botaoDoTitulo(fixture)).not.toBeNull();
    http.verify();
    fixture.destroy();
  }));

  it('sem o canal de avisos, a página é pedida do mesmo jeito e o que terminou aparece quando ele abre', fakeAsync(() => {
    const fixture = montar(SEM_PROJECAO);
    const http = TestBed.inject(HttpTestingController);

    http.expectOne(EVENTS_URL).flush('', { status: 429, statusText: 'Too Many Requests' });

    const lote = http.expectOne(BATCH_URL);
    expect(lote.request.body).toEqual({ ids: ['Qg', 'Qw'] });
    aceitar(lote);
    fixture.detectChanges();

    expect(situacoes(fixture)).toEqual(['Não conforme', 'Atualizando', 'Atualizando']);
    expect(textoDoBotaoDoTitulo(fixture)).toBe('Atualizar');
    expect(botaoDoTitulo(fixture)?.disabled).toBeFalse();
    http.verify();

    tick(RECONNECTION_WAIT_MS);

    const aberto = new Canal(http.expectOne(EVENTS_URL));
    aberto.enviar('ping');
    estadoPedido(http).flush(PARADO);
    http
      .expectOne(FIRST_PAGE)
      .flush([SEM_PROJECAO[0], equipamento('Qg', '884120', NORMAL), SEM_PROJECAO[2]], {
        headers: { 'X-Total-Count': '3' },
      });
    fixture.detectChanges();

    expect(http.expectOne(BATCH_URL).request.body).toEqual({ ids: ['Qw'] });
    expect(situacoes(fixture)).toEqual(['Não conforme', 'Normal', 'Atualizando']);
    expect(textoDoBotaoDoTitulo(fixture)).toBe('Atualizar');
    http.verify();
    fixture.destroy();
  }));
});

describe('EquipmentListComponent: botão Atualizar do título', () => {
  it('fica na linha do título, com o estilo do botão primário e o ícone à direita', fakeAsync(() => {
    const fixture = montar();
    const titulo = botaoDoTitulo(fixture) as HTMLButtonElement;

    expect(titulo.closest('[acoes]')?.parentElement?.querySelector('h1')?.textContent)
      .toContain('Equipamentos');
    expect(titulo.closest('[acoes]')?.parentElement?.classList).toContain('justify-between');
    for (const classe of ['bg-lactec-primary', 'text-lactec-on-primary', 'rounded-lg', 'font-semibold']) {
      expect(titulo.classList).toContain(classe);
    }
    expect(textoDoBotaoDoTitulo(fixture)).toBe('Atualizar');
    expect(titulo.lastElementChild?.tagName.toLowerCase()).toBe('mat-icon');
    expect(titulo.lastElementChild?.textContent?.trim()).toBe('sync');
    expect(titulo.disabled).toBeFalse();
  }));

  it('pede a atualização geral uma vez, mostra X de Y a cada equipamento e volta no aviso de conclusão', fakeAsync(() => {
    const fixture = montar([equipamento('QQ', '571289', NAO_CONFORME)]);
    const http = TestBed.inject(HttpTestingController);
    const canal = conectar(fixture);

    botaoDoTitulo(fixture)?.click();
    botaoDoTitulo(fixture)?.click();
    fixture.detectChanges();

    const pedido = pedidoGeral(http);
    expect(textoDoBotaoDoTitulo(fixture)).toBe('Atualizar');
    expect(botaoDoTitulo(fixture)?.disabled).toBeTrue();
    expect(botaoDoTitulo(fixture)?.getAttribute('aria-busy')).toBe('true');
    expect(botaoDoTitulo(fixture)?.querySelector('mat-icon')?.classList).toContain('animate-spin');

    pedido.flush({ running: true, done: 0, total: 2 }, { status: 202, statusText: 'Accepted' });
    fixture.detectChanges();

    expect(textoDoBotaoDoTitulo(fixture)).toBe('Atualizando… 0 de 2');

    canal.enviar('equipamento.atualizado', aviso('QQ', NORMAL), 1);
    canal.enviar('carga.progresso', { running: true, done: 1, total: 2 }, 2);
    fixture.detectChanges();

    expect(textoDoBotaoDoTitulo(fixture)).toBe('Atualizando… 1 de 2');
    expect(situacoes(fixture)).toEqual(['Normal']);
    http.expectNone(FIRST_PAGE);

    canal.enviar(
      'carga.concluida',
      { status: 'success', at: '2026-11-10T09:00:00Z', done: 2, total: 2, reportsRead: 3 },
      3,
    );
    http
      .expectOne(FIRST_PAGE)
      .flush([equipamento('QQ', '571289', NORMAL), equipamento('Qg', '884120', NORMAL)], {
        headers: { 'X-Total-Count': '2' },
      });
    fixture.detectChanges();

    expect(textoDoBotaoDoTitulo(fixture)).toBe('Atualizar');
    expect(botaoDoTitulo(fixture)?.disabled).toBeFalse();
    expect(botaoDoTitulo(fixture)?.querySelector('mat-icon')?.classList).not.toContain('animate-spin');
    expect(situacoes(fixture)).toEqual(['Normal', 'Normal']);
    http.verify();
    fixture.destroy();
  }));

  it('mudar de página durante a atualização geral mantém "Atualizando… X de Y" e só pede a página nova', fakeAsync(() => {
    const fixture = montar(SEM_PROJECAO, 120);
    const http = TestBed.inject(HttpTestingController);

    aceitar(http.expectOne(BATCH_URL));
    const canal = conectar(fixture);
    aceitar(http.expectOne(BATCH_URL));
    botaoDoTitulo(fixture)?.click();
    pedidoGeral(http).flush({ running: true, done: 0, total: 120 });
    canal.enviar('carga.progresso', { running: true, done: 5, total: 120 }, 1);
    fixture.detectChanges();

    expect(textoDoBotaoDoTitulo(fixture)).toBe('Atualizando… 5 de 120');

    irParaAProximaPagina(fixture);
    http
      .expectOne(SECOND_PAGE)
      .flush([SEM_PROJECAO[2], equipamento('RA', '111111', null)], { headers: { 'X-Total-Count': '120' } });
    fixture.detectChanges();

    const lote = http.expectOne(BATCH_URL);
    expect(lote.request.body).toEqual({ ids: ['Qw', 'RA'] });
    aceitar(lote);
    fixture.detectChanges();

    expect(textoDoBotaoDoTitulo(fixture)).toBe('Atualizando… 5 de 120');
    expect(botaoDoTitulo(fixture)?.disabled).toBeTrue();
    expect(situacoes(fixture)).toEqual(['Atualizando', 'Atualizando']);

    botaoDoTitulo(fixture)?.click();
    canal.enviar('equipamento.atualizado', aviso('RA', NORMAL), 2);
    canal.enviar('carga.progresso', { running: true, done: 6, total: 120 }, 3);
    fixture.detectChanges();

    expect(textoDoBotaoDoTitulo(fixture)).toBe('Atualizando… 6 de 120');
    expect(situacoes(fixture)).toEqual(['Atualizando', 'Normal']);
    expect(http.match(EVENTS_URL).length).toBe(0);
    http.verify();
    fixture.destroy();
  }));

  it('sem teto de tempo: o título segue atualizando até o aviso de conclusão', fakeAsync(() => {
    const fixture = montar([equipamento('QQ', '571289', NAO_CONFORME)]);
    const http = TestBed.inject(HttpTestingController);
    const canal = conectar(fixture);

    botaoDoTitulo(fixture)?.click();
    pedidoGeral(http).flush({ running: true, done: 0, total: 900 });
    tick(ONE_HOUR_MS);
    fixture.detectChanges();

    expect(textoDoBotaoDoTitulo(fixture)).toBe('Atualizando… 0 de 900');
    expect(botaoDoTitulo(fixture)?.disabled).toBeTrue();
    expect(canal.pedido.cancelled).toBeFalse();
    http.verify();
    fixture.destroy();
  }));

  it('ao abrir a tela com a atualização geral em andamento, o botão já mostra o progresso do servidor', fakeAsync(() => {
    const fixture = montar([equipamento('QQ', '571289', NAO_CONFORME)]);
    const http = TestBed.inject(HttpTestingController);

    conectar(fixture, { running: true, done: 40, total: 300 });

    expect(textoDoBotaoDoTitulo(fixture)).toBe('Atualizando… 40 de 300');
    expect(botaoDoTitulo(fixture)?.disabled).toBeTrue();

    botaoDoTitulo(fixture)?.click();

    http.verify();
    fixture.destroy();
  }));

  it('resposta que chega depois do aviso de conclusão não prende o botão: vale o estado do servidor', fakeAsync(() => {
    const fixture = montar([equipamento('QQ', '571289', NAO_CONFORME)]);
    const http = TestBed.inject(HttpTestingController);
    const canal = conectar(fixture);

    botaoDoTitulo(fixture)?.click();
    const pedido = pedidoGeral(http);
    canal.enviar(
      'carga.concluida',
      { status: 'success', at: '2026-11-10T09:00:00Z', done: 1, total: 1, reportsRead: 0 },
      1,
    );
    http.expectOne(FIRST_PAGE).flush([equipamento('QQ', '571289', NORMAL)], { headers: { 'X-Total-Count': '1' } });
    pedido.flush({ running: true, done: 0, total: 1 });
    estadoPedido(http).flush(PARADO);
    fixture.detectChanges();

    expect(textoDoBotaoDoTitulo(fixture)).toBe('Atualizar');
    expect(botaoDoTitulo(fixture)?.disabled).toBeFalse();
    http.verify();
    fixture.destroy();
  }));

  it('sem nada para atualizar, o botão volta na resposta e a lista e a contagem são relidas', fakeAsync(() => {
    const fixture = montar([equipamento('QQ', '571289', NAO_CONFORME)]);
    const http = TestBed.inject(HttpTestingController);

    conectar(fixture);
    tick(STATUS_COUNT_REFRESH_MS);
    const contagensAntes = contagens.searches.length;

    botaoDoTitulo(fixture)?.click();
    pedidoGeral(http).flush(PARADO);
    http
      .expectOne(FIRST_PAGE)
      .flush([equipamento('QQ', '571289', NORMAL)], { headers: { 'X-Total-Count': '1' } });
    tick(STATUS_COUNT_REFRESH_MS);
    fixture.detectChanges();

    expect(textoDoBotaoDoTitulo(fixture)).toBe('Atualizar');
    expect(botaoDoTitulo(fixture)?.disabled).toBeFalse();
    expect(botaoDoTitulo(fixture)?.querySelector('mat-icon')?.classList).not.toContain('animate-spin');
    expect(situacoes(fixture)).toEqual(['Normal']);
    expect(contagens.searches.length).toBe(contagensAntes + 1);
    http.verify();
    fixture.destroy();
  }));

  it('no Backend Lab, atualiza a situação pela lista sem assinar o canal', fakeAsync(() => {
    const fixture = montar([equipamento('QQ', '571289', NAO_CONFORME)], 1, 'backend-lab');
    const http = TestBed.inject(HttpTestingController);

    http.expectNone(EVENTS_URL);
    expect(situacoes(fixture)).toEqual(['Não conforme']);

    botaoDoTitulo(fixture)?.click();
    pedidoGeral(http).flush(PARADO, { status: 202, statusText: 'Accepted' });
    http.expectOne(FIRST_PAGE)
      .flush([equipamento('QQ', '571289', NORMAL)], { headers: { 'X-Total-Count': '1' } });
    tick(STATUS_COUNT_REFRESH_MS);
    fixture.detectChanges();

    expect(situacoes(fixture)).toEqual(['Normal']);
    expect(botaoDoTitulo(fixture)?.disabled).toBeFalse();
    http.expectNone(EVENTS_URL);
    http.verify();
    fixture.destroy();
  }));

  it('sem o canal de avisos, o título só diz Atualizando quando o servidor responde que há atualização geral', fakeAsync(() => {
    const fixture = montar([equipamento('QQ', '571289', NAO_CONFORME)]);
    const http = TestBed.inject(HttpTestingController);

    http.expectOne(EVENTS_URL).flush('', { status: 429, statusText: 'Too Many Requests' });
    fixture.detectChanges();

    expect(textoDoBotaoDoTitulo(fixture)).toBe('Atualizar');

    botaoDoTitulo(fixture)?.click();
    fixture.detectChanges();

    expect(textoDoBotaoDoTitulo(fixture)).toBe('Atualizar');
    expect(botaoDoTitulo(fixture)?.disabled).toBeTrue();

    pedidoGeral(http).flush(PARADO);
    http.expectOne(FIRST_PAGE).flush(montadas, { headers: { 'X-Total-Count': String(totalMontado) } });
    fixture.detectChanges();

    expect(textoDoBotaoDoTitulo(fixture)).toBe('Atualizar');
    expect(botaoDoTitulo(fixture)?.disabled).toBeFalse();

    botaoDoTitulo(fixture)?.click();
    pedidoGeral(http).flush({ running: true, done: 0, total: 8 });
    fixture.detectChanges();

    expect(textoDoBotaoDoTitulo(fixture)).toBe('Atualizando… 0 de 8');
    http.verify();

    tick(RECONNECTION_WAIT_MS);

    const aberto = new Canal(http.expectOne(EVENTS_URL));
    aberto.enviar('ping');
    estadoPedido(http).flush(PARADO);
    http
      .expectOne(FIRST_PAGE)
      .flush([equipamento('QQ', '571289', NORMAL)], { headers: { 'X-Total-Count': '1' } });
    fixture.detectChanges();

    expect(textoDoBotaoDoTitulo(fixture)).toBe('Atualizar');
    expect(situacoes(fixture)).toEqual(['Normal']);
    http.verify();
    fixture.destroy();
  }));

  it('conclusão com falha e falha no pedido devolvem o botão e dizem que não deu', fakeAsync(() => {
    const fixture = montar([equipamento('QQ', '571289', NAO_CONFORME)]);
    const http = TestBed.inject(HttpTestingController);
    const canal = conectar(fixture);
    const alerta = (): string | undefined =>
      (fixture.nativeElement as HTMLElement).querySelector('app-page-header [role="alert"]')?.textContent ?? undefined;

    botaoDoTitulo(fixture)?.click();
    pedidoGeral(http).flush({ code: 'falha' }, { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();

    expect(textoDoBotaoDoTitulo(fixture)).toBe('Atualizar');
    expect(botaoDoTitulo(fixture)?.disabled).toBeFalse();
    expect(alerta()).toContain('Não foi possível atualizar');

    botaoDoTitulo(fixture)?.click();
    fixture.detectChanges();

    expect(alerta()).toBeUndefined();

    pedidoGeral(http).flush({ running: true, done: 0, total: 1 });
    canal.enviar(
      'carga.concluida',
      { status: 'failure', at: '2026-11-10T09:00:00Z', done: 1, total: 1, reportsRead: 0 },
      1,
    );
    http.expectOne(FIRST_PAGE).flush([equipamento('QQ', '571289', NAO_CONFORME)], { headers: { 'X-Total-Count': '1' } });
    fixture.detectChanges();

    expect(textoDoBotaoDoTitulo(fixture)).toBe('Atualizar');
    expect(alerta()).toContain('Não foi possível atualizar');
    http.verify();
    fixture.destroy();
  }));

  it('a célula da situação reserva a mesma largura para rótulo, botão e atualizando', fakeAsync(() => {
    const fixture = montar(SEM_PROJECAO);
    const http = TestBed.inject(HttpTestingController);

    http.expectOne(EVENTS_URL);
    aceitar(http.expectOne(BATCH_URL), ['Qg']);
    http.expectOne(FIRST_PAGE).flush(SEM_PROJECAO, { headers: { 'X-Total-Count': '3' } });
    fixture.detectChanges();
    const celulas = Array.from(
      (fixture.nativeElement as HTMLElement).querySelectorAll('tbody tr[data-row] app-equipment-status'),
    );

    expect(situacoes(fixture)).toEqual(['Não conforme', 'Atualizando', 'Atualizar']);
    expect(celulas.length).toBe(3);
    for (const celula of celulas) {
      expect(celula.classList).toContain('w-40');
      expect(celula.classList).toContain('h-6');
      expect(celula.querySelector('app-status-pill > span, button')?.classList).toContain('w-40');
      expect(celula.querySelector('app-status-pill > span, button')?.classList).toContain('h-6');
    }
    http.verify();
    fixture.destroy();
  }));
});

describe('EquipmentListComponent: botões de situação com a contagem', () => {
  const CONTAGENS = {
    'nao-conforme': 60,
    alerta: 12,
    normal: 1,
    'sem-laudo': 4,
    'sem-classificacao': 2,
  };

  function digitar(fixture: Tela, texto: string): void {
    const campo = (fixture.nativeElement as HTMLElement).querySelector('input') as HTMLInputElement;
    campo.value = texto;
    campo.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    tick(SEARCH_DEBOUNCE_MS);
    renderMeasuredTable(fixture);
  }

  it('mostra a quantidade de cada situação, com Sem classificação só quando há alguma', fakeAsync(() => {
    contagens.answer = CONTAGENS;
    const fixture = montar(LIST, 252);

    expect(contagens.searches).toEqual([null]);
    expect(nomesDosBotoesDeSituacao(fixture)).toEqual([
      'Todos: 252 equipamentos',
      'Não conforme: 60 equipamentos',
      'Alerta: 12 equipamentos',
      'Normal: 1 equipamento',
      'Sem resultado: 4 equipamentos',
      'Sem classificação: 2 equipamentos',
    ]);
    expect(situacaoApertada(fixture)).toEqual(['Todos: 252 equipamentos']);
    expect((fixture.nativeElement as HTMLElement).textContent)
      .toContain('contam só os equipamentos com laudos já lidos');
    fixture.destroy();
  }));

  it('clicar num botão filtra pela situação e clicar de novo no ativo limpa o filtro', fakeAsync(() => {
    contagens.answer = CONTAGENS;
    const fixture = montar(LIST, 252);
    const http = TestBed.inject(HttpTestingController);

    escolherSituacao(fixture, 'alerta');
    http.expectOne(`${FIRST_PAGE}&status=alerta`).flush([], { headers: { 'X-Total-Count': '12' } });
    fixture.detectChanges();

    expect(situacaoApertada(fixture)).toEqual(['Alerta: 12 equipamentos']);
    expect(nomesDosBotoesDeSituacao(fixture)[0]).toBe('Todos: 252 equipamentos');

    escolherSituacao(fixture, 'alerta');
    const semFiltro = http.expectOne(FIRST_PAGE);
    expect(semFiltro.request.params.has('status')).toBeFalse();
    semFiltro.flush(LIST, { headers: { 'X-Total-Count': '252' } });
    fixture.detectChanges();

    expect(situacaoApertada(fixture)).toEqual(['Todos: 252 equipamentos']);
    expect(contagens.searches).toEqual([null]);
    fixture.destroy();
  }));

  it('a contagem acompanha a busca, e o total de Todos some enquanto a lista filtrada não o informa', fakeAsync(() => {
    contagens.answer = CONTAGENS;
    const fixture = montar(LIST, 252);
    const http = TestBed.inject(HttpTestingController);

    escolherSituacao(fixture, 'normal');
    http.expectOne(`${FIRST_PAGE}&status=normal`).flush([], { headers: { 'X-Total-Count': '1' } });
    contagens.answer = { ...CONTAGENS, normal: 0, alerta: 3 };
    digitar(fixture, ' TR-0 ');
    http
      .expectOne(`${FIRST_PAGE}&search=TR-0&status=normal`)
      .flush([], { headers: { 'X-Total-Count': '0' } });
    fixture.detectChanges();

    expect(contagens.searches).toEqual([null, 'TR-0']);
    expect(nomesDosBotoesDeSituacao(fixture)).toEqual([
      'Todos: quantidade indisponível',
      'Não conforme: 60 equipamentos',
      'Alerta: 3 equipamentos',
      'Normal: 0 equipamentos',
      'Sem resultado: 4 equipamentos',
      'Sem classificação: 2 equipamentos',
    ]);

    escolherSituacao(fixture, null);
    http.expectOne(`${FIRST_PAGE}&search=TR-0`).flush(LIST, { headers: { 'X-Total-Count': '7' } });
    fixture.detectChanges();

    expect(nomesDosBotoesDeSituacao(fixture)[0]).toBe('Todos: 7 equipamentos');
    expect(contagens.searches).toEqual([null, 'TR-0']);
    fixture.destroy();
  }));

  it('cada equipamento atualizado soma e subtrai na contagem na hora, sem pedir nada ao servidor', fakeAsync(() => {
    contagens.answer = CONTAGENS;
    const fixture = montar(LIDOS, 252);
    const http = TestBed.inject(HttpTestingController);
    const canal = conectar(fixture);
    contagens.searches.length = 0;

    canal.enviar('equipamento.atualizado', aviso('Qg', alerta('40'), 'normal'), 1);
    canal.enviar('equipamento.atualizado', aviso('ZZ', NORMAL), 2);
    canal.enviar('equipamento.atualizado', aviso('ZX', NAO_CONFORME, 'sem-laudo'), 3);
    canal.enviar('equipamento.atualizado', aviso('ZY', null), 4);
    canal.enviar('equipamento.atualizado', aviso('QQ', NAO_CONFORME, 'nao-conforme'), 5);
    fixture.detectChanges();

    expect(nomesDosBotoesDeSituacao(fixture)).toEqual([
      'Todos: 252 equipamentos',
      'Não conforme: 61 equipamentos',
      'Alerta: 13 equipamentos',
      'Normal: 1 equipamento',
      'Sem resultado: 3 equipamentos',
      'Sem classificação: 2 equipamentos',
    ]);
    expect(situacoes(fixture)).toEqual(['Não conforme', 'Alerta', 'Normal']);
    expect(faixa(fixture)).toBe('1-3 de 252');

    tick(STATUS_COUNT_REFRESH_MS * 3);

    expect(contagens.searches).toEqual([]);
    http.verify();
    fixture.destroy();
  }));

  it('com busca digitada a tela não soma sozinha: pede a contagem da busca uma vez depois da rajada', fakeAsync(() => {
    contagens.answer = CONTAGENS;
    const fixture = montar(LIDOS, 252);
    const http = TestBed.inject(HttpTestingController);
    const canal = conectar(fixture);

    digitar(fixture, 'TR-0');
    http.expectOne(`${FIRST_PAGE}&search=TR-0`).flush(LIDOS, { headers: { 'X-Total-Count': '3' } });
    fixture.detectChanges();
    contagens.searches.length = 0;
    contagens.answer = { ...CONTAGENS, normal: 7 };

    canal.enviar('equipamento.atualizado', aviso('ZZ', NORMAL), 1);
    canal.enviar('equipamento.atualizado', aviso('ZX', NORMAL, 'alerta'), 2);
    fixture.detectChanges();

    expect(contagens.searches).toEqual([]);
    expect(nomesDosBotoesDeSituacao(fixture)).toContain('Normal: 1 equipamento');
    expect(nomesDosBotoesDeSituacao(fixture)).toContain('Alerta: 12 equipamentos');

    tick(STATUS_COUNT_REFRESH_MS);
    fixture.detectChanges();

    expect(contagens.searches).toEqual(['TR-0']);
    expect(nomesDosBotoesDeSituacao(fixture)).toContain('Normal: 7 equipamentos');

    tick(STATUS_COUNT_REFRESH_MS * 3);

    expect(contagens.searches).toEqual(['TR-0']);
    http.verify();
    fixture.destroy();
  }));

  it('o fim da atualização geral, o aviso de recarregar e a reconexão conferem a contagem com o servidor', fakeAsync(() => {
    contagens.answer = CONTAGENS;
    const fixture = montar(LIDOS, 252);
    const http = TestBed.inject(HttpTestingController);
    const canal = conectar(fixture);

    expect(contagens.searches).toEqual([null, null]);
    contagens.searches.length = 0;

    canal.enviar('equipamento.atualizado', aviso('ZZ', NORMAL), 1);
    fixture.detectChanges();

    expect(nomesDosBotoesDeSituacao(fixture)).toContain('Normal: 2 equipamentos');

    contagens.answer = { ...CONTAGENS, normal: 9 };
    canal.enviar(
      'carga.concluida',
      { status: 'success', at: '2026-11-10T09:00:00Z', done: 3, total: 3, reportsRead: 9 },
      2,
    );
    http.expectOne(FIRST_PAGE).flush(LIDOS, { headers: { 'X-Total-Count': '252' } });
    fixture.detectChanges();

    expect(contagens.searches).toEqual([null]);
    expect(nomesDosBotoesDeSituacao(fixture)).toContain('Normal: 9 equipamentos');

    contagens.answer = { ...CONTAGENS, normal: 10 };
    canal.enviar('recarregar');
    estadoPedido(http).flush(PARADO);
    http.expectOne(FIRST_PAGE).flush(LIDOS, { headers: { 'X-Total-Count': '252' } });
    fixture.detectChanges();

    expect(contagens.searches).toEqual([null, null]);
    expect(nomesDosBotoesDeSituacao(fixture)).toContain('Normal: 10 equipamentos');

    contagens.answer = { ...CONTAGENS, normal: 11 };
    canal.pedido.error(new ProgressEvent('error'));
    tick(RECONNECTION_WAIT_MS);
    new Canal(http.expectOne(EVENTS_URL)).enviar('ping');
    estadoPedido(http).flush(PARADO);
    http.expectOne(FIRST_PAGE).flush(LIDOS, { headers: { 'X-Total-Count': '252' } });
    fixture.detectChanges();

    expect(contagens.searches).toEqual([null, null, null]);
    expect(nomesDosBotoesDeSituacao(fixture)).toContain('Normal: 11 equipamentos');

    tick(STATUS_COUNT_REFRESH_MS * 3);

    expect(contagens.searches).toEqual([null, null, null]);
    http.verify();
    fixture.destroy();
  }));

  it('aviso que chega com a conferência ainda em viagem soma na hora e marca outra conferência', fakeAsync(() => {
    contagens.answer = CONTAGENS;
    const fixture = montar(LIDOS, 252);
    const http = TestBed.inject(HttpTestingController);
    const canal = conectar(fixture);
    contagens.searches.length = 0;

    contagens.hold();
    canal.enviar('recarregar');
    estadoPedido(http).flush(PARADO);
    http.expectOne(FIRST_PAGE).flush(LIDOS, { headers: { 'X-Total-Count': '252' } });
    canal.enviar('equipamento.atualizado', aviso('ZZ', NORMAL), 1);
    fixture.detectChanges();

    expect(contagens.searches).toEqual([null]);
    expect(nomesDosBotoesDeSituacao(fixture)).toContain('Normal: 2 equipamentos');

    contagens.release();
    fixture.detectChanges();

    expect(nomesDosBotoesDeSituacao(fixture)).toContain('Normal: 1 equipamento');

    contagens.answer = { ...CONTAGENS, normal: 2 };
    tick(STATUS_COUNT_REFRESH_MS);
    fixture.detectChanges();

    expect(contagens.searches).toEqual([null, null]);
    expect(nomesDosBotoesDeSituacao(fixture)).toContain('Normal: 2 equipamentos');

    tick(STATUS_COUNT_REFRESH_MS * 3);

    expect(contagens.searches).toEqual([null, null]);
    http.verify();
    fixture.destroy();
  }));

  it('onde o ambiente não tem a situação, os botões somem, o filtro cai e a contagem não é pedida de novo', fakeAsync(() => {
    contagens.answer = { status: 404, code: 'equipment-status-unavailable' };
    const fixture = montar();
    const http = TestBed.inject(HttpTestingController);

    expect(botoesDeSituacao(fixture)).toEqual([]);
    expect((fixture.nativeElement as HTMLElement).textContent).not.toContain('laudos já lidos');

    digitar(fixture, 'TR-0');
    http.expectOne(`${FIRST_PAGE}&search=TR-0`).flush(LIST, { headers: { 'X-Total-Count': '3' } });

    expect(contagens.searches).toEqual([null]);
    http.verify();
    fixture.destroy();
  }));

  it('contagem que falha deixa os botões filtrando, com a quantidade indisponível', fakeAsync(() => {
    contagens.answer = { status: 502, code: 'equipment-status-store-unavailable' };
    const fixture = montar();
    const http = TestBed.inject(HttpTestingController);

    expect(nomesDosBotoesDeSituacao(fixture)).toEqual([
      'Todos: 3 equipamentos',
      'Não conforme: quantidade indisponível',
      'Alerta: quantidade indisponível',
      'Normal: quantidade indisponível',
      'Sem resultado: quantidade indisponível',
    ]);

    escolherSituacao(fixture, 'sem-laudo');
    http.expectOne(`${FIRST_PAGE}&status=sem-laudo`).flush([], { headers: { 'X-Total-Count': '0' } });
    fixture.detectChanges();

    expect(situacaoApertada(fixture)).toEqual(['Sem resultado: quantidade indisponível']);
    fixture.destroy();
  }));
});

describe('EquipmentListComponent: linhas ao vivo no filtro de situação', () => {
  function emAlerta(numero: number): Equipment {
    return equipamento(`A${numero}`, `SERIE-${numero}`, alerta(`${numero}0`));
  }

  function abrirEmAlerta(
    rows: Equipment[],
    total: number,
    tamanho: string | null = null,
  ): { fixture: Tela; http: HttpTestingController; canal: Canal } {
    contagens.answer = { ...NO_STATUS_COUNTS, alerta: total, normal: 5 };

    const fixture = montar(LIDOS, 40);
    const http = TestBed.inject(HttpTestingController);
    const canal = conectar(fixture);
    let pagina = FIRST_PAGE;

    if (tamanho) {
      escolherTamanho(fixture, tamanho);
      pagina = `${LIST_URL}?page=1&pageSize=${tamanho}`;
      http.expectOne(pagina).flush(LIDOS, { headers: { 'X-Total-Count': '40' } });
      fixture.detectChanges();
    }

    escolherSituacao(fixture, 'alerta');
    http.expectOne(`${pagina}&status=alerta`).flush(rows, { headers: { 'X-Total-Count': String(total) } });
    fixture.detectChanges();
    contagens.searches.length = 0;

    return { fixture, http, canal };
  }

  it('filtro em alerta com 3: o quarto que chega já aparece, na posição da ordenação, e o contador sobe', fakeAsync(() => {
    const { fixture, http, canal } = abrirEmAlerta([emAlerta(1), emAlerta(3), emAlerta(5)], 3, '10');
    const antes = linhas(fixture);

    expect(faixa(fixture)).toBe('1-3 de 3');

    canal.enviar('equipamento.atualizado', aviso('A4', alerta('40'), 'normal'), 1);
    fixture.detectChanges();

    const depois = linhas(fixture);

    expect(series(fixture)).toEqual(['SERIE-1', 'SERIE-3', 'A4', 'SERIE-5']);
    expect(situacoes(fixture)).toEqual(['Alerta', 'Alerta', 'Alerta', 'Alerta']);
    expect([depois[0], depois[1], depois[3]]).toEqual(antes);
    expect(faixa(fixture)).toBe('1-4 de 4');
    expect(nomesDosBotoesDeSituacao(fixture).slice(0, 4)).toEqual([
      'Todos: 40 equipamentos',
      'Não conforme: 0 equipamentos',
      'Alerta: 4 equipamentos',
      'Normal: 4 equipamentos',
    ]);
    expect((fixture.nativeElement as HTMLElement).textContent).not.toContain('Carregando equipamentos');

    canal.enviar('equipamento.atualizado', aviso('A0', alerta('05')), 2);
    canal.enviar('equipamento.atualizado', aviso('A9', alerta('90'), 'sem-laudo'), 3);
    fixture.detectChanges();

    expect(series(fixture)).toEqual(['A0', 'SERIE-1', 'SERIE-3', 'A4', 'SERIE-5', 'A9']);
    expect(faixa(fixture)).toBe('1-6 de 6');
    expect(nomesDosBotoesDeSituacao(fixture)).toContain('Alerta: 6 equipamentos');

    tick(STATUS_COUNT_REFRESH_MS * 3);

    expect(contagens.searches).toEqual([]);
    http.verify();
    fixture.destroy();
  }));

  it('filtro sem nenhum equipamento mostra o primeiro que chega', fakeAsync(() => {
    const { fixture, http, canal } = abrirEmAlerta([], 0);

    expect(series(fixture)).toEqual([]);

    canal.enviar('equipamento.atualizado', aviso('A4', alerta('40')), 1);
    fixture.detectChanges();

    expect(series(fixture)).toEqual(['A4']);
    expect(faixa(fixture)).toBe('1-1 de 1');
    expect(nomesDosBotoesDeSituacao(fixture)).toContain('Alerta: 1 equipamento');
    expect(contagens.searches).toEqual([]);
    http.verify();
    fixture.destroy();
  }));

  it('página cheia não ganha linha: só o total e as páginas mudam', fakeAsync(() => {
    const { fixture, http, canal } = abrirEmAlerta([emAlerta(1), emAlerta(3), emAlerta(5)], 3);
    const antes = linhas(fixture);

    expect(paginas(fixture)).toEqual(['1']);

    canal.enviar('equipamento.atualizado', aviso('A4', alerta('40'), 'normal'), 1);
    fixture.detectChanges();

    expect(series(fixture)).toEqual(['SERIE-1', 'SERIE-3', 'SERIE-5']);
    expect(linhas(fixture)).toEqual(antes);
    expect(faixa(fixture)).toBe('1-3 de 4');
    expect(paginas(fixture)).toEqual(['1', '2']);
    expect(nomesDosBotoesDeSituacao(fixture)).toContain('Alerta: 4 equipamentos');
    expect(contagens.searches).toEqual([]);
    http.verify();
    fixture.destroy();
  }));

  it('linha que sai do filtro fica na tela com a pílula nova, e a que volta não duplica', fakeAsync(() => {
    const { fixture, http, canal } = abrirEmAlerta([emAlerta(1), emAlerta(3), emAlerta(5)], 3, '10');
    const antes = linhas(fixture);

    canal.enviar('equipamento.atualizado', aviso('A3', NORMAL, 'alerta'), 1);
    fixture.detectChanges();

    expect(series(fixture)).toEqual(['SERIE-1', 'SERIE-3', 'SERIE-5']);
    expect(situacoes(fixture)).toEqual(['Alerta', 'Normal', 'Alerta']);
    expect(linhas(fixture)).toEqual(antes);
    expect(faixa(fixture)).toBe('1-2 de 2');
    expect(nomesDosBotoesDeSituacao(fixture)).toContain('Alerta: 2 equipamentos');
    expect(nomesDosBotoesDeSituacao(fixture)).toContain('Normal: 6 equipamentos');

    canal.enviar('equipamento.atualizado', aviso('A3', alerta('30'), 'normal'), 2);
    canal.enviar('equipamento.atualizado', aviso('A3', alerta('30'), 'alerta'), 3);
    canal.enviar('equipamento.atualizado', aviso('A5', alerta('50'), 'alerta'), 4);
    fixture.detectChanges();

    expect(series(fixture)).toEqual(['SERIE-1', 'SERIE-3', 'SERIE-5']);
    expect(situacoes(fixture)).toEqual(['Alerta', 'Alerta', 'Alerta']);
    expect(linhas(fixture)).toEqual(antes);
    expect(faixa(fixture)).toBe('1-3 de 3');
    expect(nomesDosBotoesDeSituacao(fixture)).toContain('Alerta: 3 equipamentos');
    expect(contagens.searches).toEqual([]);
    http.verify();
    fixture.destroy();
  }));

  it('equipamento de outra situação não entra na lista filtrada nem mexe no total dela', fakeAsync(() => {
    const { fixture, http, canal } = abrirEmAlerta([emAlerta(1)], 1, '10');

    canal.enviar('equipamento.atualizado', aviso('N1', NORMAL), 1);
    canal.enviar('equipamento.atualizado', aviso('N2', NAO_CONFORME, 'normal'), 2);
    canal.enviar('equipamento.atualizado', aviso('N3', null), 3);
    fixture.detectChanges();

    expect(series(fixture)).toEqual(['SERIE-1']);
    expect(faixa(fixture)).toBe('1-1 de 1');
    expect(nomesDosBotoesDeSituacao(fixture).slice(0, 4)).toEqual([
      'Todos: 40 equipamentos',
      'Não conforme: 1 equipamento',
      'Alerta: 1 equipamento',
      'Normal: 5 equipamentos',
    ]);
    expect(contagens.searches).toEqual([]);
    http.verify();
    fixture.destroy();
  }));

  it('na última página com espaço, só entra quem vem depois da primeira linha dela', fakeAsync(() => {
    const { fixture, http, canal } = abrirEmAlerta([emAlerta(1), emAlerta(3), emAlerta(5)], 5);

    irParaAProximaPagina(fixture);
    http
      .expectOne(`${SECOND_PAGE}&status=alerta`)
      .flush([emAlerta(6), emAlerta(7)], { headers: { 'X-Total-Count': '5' } });
    fixture.detectChanges();

    canal.enviar('equipamento.atualizado', aviso('A2', alerta('20')), 1);
    fixture.detectChanges();

    expect(series(fixture)).toEqual(['SERIE-6', 'SERIE-7']);
    expect(faixa(fixture)).toBe('4-6 de 6');

    canal.enviar('equipamento.atualizado', aviso('A8', alerta('80')), 2);
    canal.enviar('equipamento.atualizado', aviso('A9', alerta('90')), 3);
    fixture.detectChanges();

    expect(series(fixture)).toEqual(['SERIE-6', 'SERIE-7', 'A8']);
    expect(faixa(fixture)).toBe('4-6 de 8');
    expect(paginas(fixture)).toEqual(['1', '2', '3']);
    expect(contagens.searches).toEqual([]);
    http.verify();
    fixture.destroy();
  }));

  it('com busca digitada o filtro não ganha linha nem muda de total: a contagem vem do servidor', fakeAsync(() => {
    const { fixture, http, canal } = abrirEmAlerta([emAlerta(1), emAlerta(3)], 2, '10');
    const campo = (fixture.nativeElement as HTMLElement).querySelector('input') as HTMLInputElement;

    campo.value = 'SERIE';
    campo.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    tick(SEARCH_DEBOUNCE_MS);
    renderMeasuredTable(fixture);
    http
      .expectOne(`${LIST_URL}?page=1&pageSize=10&search=SERIE&status=alerta`)
      .flush([emAlerta(1), emAlerta(3)], { headers: { 'X-Total-Count': '2' } });
    fixture.detectChanges();
    contagens.searches.length = 0;
    contagens.answer = { ...NO_STATUS_COUNTS, alerta: 3 };

    canal.enviar('equipamento.atualizado', aviso('A2', alerta('20'), 'normal'), 1);
    canal.enviar('equipamento.atualizado', aviso('A1', NORMAL, 'alerta'), 2);
    fixture.detectChanges();

    expect(series(fixture)).toEqual(['SERIE-1', 'SERIE-3']);
    expect(situacoes(fixture)).toEqual(['Normal', 'Alerta']);
    expect(faixa(fixture)).toBe('1-2 de 2');
    expect(contagens.searches).toEqual([]);

    tick(STATUS_COUNT_REFRESH_MS);
    fixture.detectChanges();

    expect(contagens.searches).toEqual(['SERIE']);
    expect(nomesDosBotoesDeSituacao(fixture)).toContain('Alerta: 3 equipamentos');
    http.verify();
    fixture.destroy();
  }));
});
