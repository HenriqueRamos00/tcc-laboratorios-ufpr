import { HttpClient, HttpEventType, provideHttpClient, type HttpDownloadProgressEvent } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { fakeAsync, TestBed, tick } from '@angular/core/testing';

import { API_URL } from '@/app/environment/env';
import type { EquipmentStatusAccepted, EquipmentSyncState } from '@/app/model/equipment';

import {
  EquipmentsService,
  EquipmentStatusUnavailable,
  type EquipmentStatusEvent,
} from './equipments.service';
import {
  CONNECTION_OPENED_EVENT,
  reconnectingServerEvents,
  RECONNECTION_WAIT_LIMIT_MS,
  RECONNECTION_WAIT_MS,
  ServerEventReader,
} from './server-events';

describe('ServerEventReader', () => {
  it('monta o evento com id, nome e dados', () => {
    const leitor = new ServerEventReader();

    expect(leitor.read('id: 7\nevent: carga.concluida\ndata: {"status":"success"}\n\n')).toEqual([
      { id: '7', name: 'carga.concluida', data: '{"status":"success"}' },
    ]);
  });

  it('guarda o pedaço que terminou no meio do evento até o resto chegar', () => {
    const leitor = new ServerEventReader();

    expect(leitor.read('event: carga.conc')).toEqual([]);
    expect(leitor.read('luida\ndata: {}\n')).toEqual([]);
    expect(leitor.read('\n')).toEqual([{ id: null, name: 'carga.concluida', data: '{}' }]);
  });

  it('ignora comentário e bloco sem evento nem dado', () => {
    const leitor = new ServerEventReader();

    expect(leitor.read(': ping\n\nid: 3\n\nevent: ping\ndata:\n\n')).toEqual([
      { id: null, name: 'ping', data: '' },
    ]);
  });

  it('aceita quebra de linha do Windows e evento sem nome', () => {
    const leitor = new ServerEventReader();

    expect(leitor.read('data: a\r\ndata: b\r\n\r\n')).toEqual([{ id: null, name: 'message', data: 'a\nb' }]);
  });
});

describe('reconnectingServerEvents', () => {
  const URL = `${API_URL}/api/events`;
  let http: HttpTestingController;
  let nomes: string[];

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    nomes = [];
  });

  function progresso(texto: string): HttpDownloadProgressEvent {
    return { type: HttpEventType.DownloadProgress, loaded: texto.length, partialText: texto };
  }

  it('avisa que a conexão abriu no primeiro evento de cada conexão', fakeAsync(() => {
    const assinatura = reconnectingServerEvents(TestBed.inject(HttpClient), URL)
      .subscribe((evento) => nomes.push(evento.name));

    http.expectOne(URL).event(progresso('event: ping\ndata:\n\n' + 'id: 1\nevent: a\ndata: {}\n\n'));

    expect(nomes).toEqual([CONNECTION_OPENED_EVENT, 'ping', 'a']);
    assinatura.unsubscribe();
  }));

  it('fluxo encerrado pelo servidor é reaberto com o último id recebido', fakeAsync(() => {
    const assinatura = reconnectingServerEvents(TestBed.inject(HttpClient), URL)
      .subscribe((evento) => nomes.push(evento.name));

    http.expectOne(URL).flush('id: 4\nevent: a\ndata: {}\n\n');
    http.expectNone(URL);
    tick(RECONNECTION_WAIT_MS);

    const reaberto = http.expectOne(URL);
    expect(reaberto.request.headers.get('Last-Event-ID')).toBe('4');

    reaberto.event(progresso('event: ping\ndata:\n\n'));

    expect(nomes).toEqual([CONNECTION_OPENED_EVENT, 'a', CONNECTION_OPENED_EVENT, 'ping']);
    assinatura.unsubscribe();
  }));

  it('falhas seguidas esperam cada vez mais, até o teto, e a espera recomeça quando a conexão abre', fakeAsync(() => {
    const assinatura = reconnectingServerEvents(TestBed.inject(HttpClient), URL).subscribe();
    const falhar = (): void =>
      http.expectOne(URL).flush(null, { status: 503, statusText: 'Service Unavailable' });

    falhar();
    tick(RECONNECTION_WAIT_MS);
    falhar();
    tick(RECONNECTION_WAIT_MS);
    http.expectNone(URL);
    tick(RECONNECTION_WAIT_MS);

    for (let falha = 3; falha <= 12; falha++) {
      falhar();
      tick(RECONNECTION_WAIT_LIMIT_MS);
    }

    const aberto = http.expectOne(URL);
    aberto.event(progresso('event: ping\ndata:\n\n'));
    aberto.error(new ProgressEvent('error'));
    tick(RECONNECTION_WAIT_MS);

    http.expectOne(URL);
    assinatura.unsubscribe();
  }));
});

describe('EquipmentsService: situação pelos laudos', () => {
  let service: EquipmentsService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(EquipmentsService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('manda o filtro de situação junto com a página e a busca', () => {
    service.list({ page: 2, pageSize: 10, search: ' tr ', status: 'nao-conforme' }).subscribe();

    const pedido = http.expectOne(
      `${API_URL}/api/equipments?page=2&pageSize=10&search=tr&status=nao-conforme`,
    );
    pedido.flush([]);

    expect(pedido.request.method).toBe('GET');
  });

  it('põe um equipamento na fila por POST, com o identificador opaco', () => {
    let recebido: EquipmentStatusAccepted | undefined;

    service.refreshStatus('eq/1').subscribe((corpo) => (recebido = corpo));
    const pedido = http.expectOne(`${API_URL}/api/equipments/eq%2F1/status/refresh`);
    pedido.flush({ accepted: 1, pending: ['eq/1'] });

    expect(pedido.request.method).toBe('POST');
    expect(recebido).toEqual({ accepted: 1, pending: ['eq/1'] });
  });

  it('pede a atualização geral por POST e consulta o andamento dela por GET', () => {
    const recebidos: EquipmentSyncState[] = [];

    service.refreshAllStatuses().subscribe((estado) => recebidos.push(estado));
    const pedido = http.expectOne(`${API_URL}/api/equipments/status/sync`);
    pedido.flush({ running: true, done: 0, total: 8 });
    service.syncState().subscribe((estado) => recebidos.push(estado));
    const consulta = http.expectOne(`${API_URL}/api/equipments/status/sync`);
    consulta.flush({ running: true, done: 3, total: 8 });

    expect(pedido.request.method).toBe('POST');
    expect(consulta.request.method).toBe('GET');
    expect(recebidos).toEqual([
      { running: true, done: 0, total: 8 },
      { running: true, done: 3, total: 8 },
    ]);
  });

  it('a consulta do andamento também distingue o ambiente sem a projeção', () => {
    const erros: unknown[] = [];

    service.syncState().subscribe({ error: (erro: unknown) => erros.push(erro) });
    http.expectOne(`${API_URL}/api/equipments/status/sync`)
      .flush({ code: 'equipment-status-unavailable' }, { status: 404, statusText: 'Not Found' });

    expect(erros[0]).toBeInstanceOf(EquipmentStatusUnavailable);
  });

  it('distingue o ambiente sem a projeção de um equipamento que não existe', () => {
    const erros: unknown[] = [];

    service.refreshStatus('a').subscribe({ error: (erro: unknown) => erros.push(erro) });
    http.expectOne(`${API_URL}/api/equipments/a/status/refresh`)
      .flush({ code: 'equipment-status-unavailable' }, { status: 404, statusText: 'Not Found' });
    service.refreshStatus('b').subscribe({ error: (erro: unknown) => erros.push(erro) });
    http.expectOne(`${API_URL}/api/equipments/b/status/refresh`)
      .flush({ code: 'equipment-without-analysis' }, { status: 404, statusText: 'Not Found' });

    expect(erros[0]).toBeInstanceOf(EquipmentStatusUnavailable);
    expect(erros[1]).not.toBeInstanceOf(EquipmentStatusUnavailable);
  });

  it('lê a situação de um equipamento, e nulo quando ele ainda não está na projeção', () => {
    const recebidos: unknown[] = [];

    service.status('eq').subscribe((corpo) => recebidos.push(corpo));
    http.expectOne(`${API_URL}/api/equipments/eq/status`).flush(null, { status: 204, statusText: 'No Content' });

    expect(recebidos).toEqual([null]);
  });

  it('traduz os eventos da fila e deixa passar em branco o que não conhece', () => {
    const eventos: EquipmentStatusEvent[] = [];
    const situacao = {
      overall: 'normal',
      chromatography: null,
      physicalChemical: null,
      lastReportDate: null,
      updatedAt: '2026-11-10T09:00:00Z',
      sortKey: '50',
    };
    const aviso = {
      id: 'QQ',
      previous: 'alerta',
      current: 'normal',
      row: { id: 'QQ', serialNumber: '571289', tag: '571289', status: situacao },
      failed: false,
    };
    const fim = { status: 'success', at: '2026-11-10T09:00:00Z', done: 2, total: 2, reportsRead: 3 };

    const assinatura = service.statusEvents().subscribe((evento) => eventos.push(evento));
    const pedido = http.expectOne(`${API_URL}/api/events`);
    const texto =
      'event: ping\ndata:\n\n'
      + `id: 4\nevent: equipamento.atualizado\ndata: ${JSON.stringify(aviso)}\n\n`
      + 'id: 5\nevent: carga.progresso\ndata: {"running":true,"done":1,"total":2}\n\n'
      + 'event: outro.evento\ndata: {}\n\n'
      + `id: 6\nevent: carga.concluida\ndata: ${JSON.stringify(fim)}\n\n`
      + 'event: recarregar\ndata:\n\n';
    pedido.event({
      type: HttpEventType.DownloadProgress,
      loaded: texto.length,
      partialText: texto,
    } as HttpDownloadProgressEvent);

    expect(pedido.request.headers.get('Accept')).toBe('text/event-stream');
    expect(eventos).toEqual([
      { kind: 'opened' },
      { kind: 'equipment', notice: aviso },
      { kind: 'progress', state: { running: true, done: 1, total: 2 } },
      { kind: 'finished', notice: fim },
      { kind: 'reload' },
    ] as EquipmentStatusEvent[]);
    assinatura.unsubscribe();
  });
});
