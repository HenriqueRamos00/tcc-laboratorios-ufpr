import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { catchError, EMPTY, mergeMap, map, type MonoTypeOperatorFunction, Observable, of, throwError } from 'rxjs';

import { API_URL } from '@/app/environment/env';
import type {
  Equipment,
  EquipmentDetail,
  EquipmentOverallStatus,
  EquipmentRefreshedNotice,
  EquipmentReport,
  EquipmentStatus,
  EquipmentStatusAccepted,
  EquipmentStatusCounts,
  EquipmentSyncState,
  LoadFinishedNotice,
} from '@/app/model/equipment';
import { pageParams, toPage, type Page, type PageRequest } from '@/app/model/page';
import { toDownloadedFile, type DownloadedFile } from '@shared/file-download';

import { CONNECTION_OPENED_EVENT, reconnectingServerEvents, type ServerEvent } from './server-events';

export const EQUIPMENT_SEARCH_MAX_LENGTH = 100;

export const EQUIPMENT_REFRESHED_EVENT = 'equipamento.atualizado';

export const LOAD_PROGRESS_EVENT = 'carga.progresso';

export const LOAD_FINISHED_EVENT = 'carga.concluida';

export const RELOAD_EVENT = 'recarregar';

export type EquipmentStatusEvent =
  | { readonly kind: 'opened' }
  | { readonly kind: 'reload' }
  | { readonly kind: 'equipment'; readonly notice: EquipmentRefreshedNotice }
  | { readonly kind: 'progress'; readonly state: EquipmentSyncState }
  | { readonly kind: 'finished'; readonly notice: LoadFinishedNotice };

export const STATUS_BATCH_LIMIT = 100;

const STATUS_UNAVAILABLE_CODE = 'equipment-status-unavailable';

export interface EquipmentListRequest extends PageRequest {
  readonly search?: string;
  readonly status?: EquipmentOverallStatus | null;
}

export class EquipmentStatusUnavailable extends Error {
  constructor() {
    super(STATUS_UNAVAILABLE_CODE);
  }
}

@Injectable({ providedIn: 'root' })
export class EquipmentsService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = `${API_URL}/api/equipments`;

  list(request: EquipmentListRequest): Observable<Page<Equipment>> {
    const search = request.search?.trim();
    const params: Record<string, string> = pageParams(request);
    if (search) params['search'] = search;
    if (request.status) params['status'] = request.status;
    return this.http
      .get<Equipment[]>(this.baseUrl, { params, observe: 'response' })
      .pipe(map((response) => toPage(response, request)));
  }

  /**
   * GET /api/equipments/{id}
   *
   * O identificador vem opaco da própria API e é usado como veio. Existe número de série
   * "111.594/1" e laudo endereçado pelo protocolo "01439/2026-004" no dado real, e a barra
   * dividiria o caminho da rota se o valor cru viajasse aqui.
   */
  findById(id: string): Observable<EquipmentDetail> {
    return this.http.get<EquipmentDetail>(`${this.baseUrl}/${encodeURIComponent(id)}`);
  }

  status(id: string): Observable<EquipmentStatus | null> {
    return this.http
      .get<EquipmentStatus | null>(`${this.baseUrl}/${encodeURIComponent(id)}/status`)
      .pipe(map((status) => status ?? null));
  }

  statusCounts(search?: string): Observable<EquipmentStatusCounts> {
    const term = search?.trim();
    const params: Record<string, string> = term ? { search: term } : {};
    return this.http
      .get<EquipmentStatusCounts>(`${this.baseUrl}/status/counts`, { params })
      .pipe(unavailableAsItsOwnError());
  }

  refreshStatus(id: string): Observable<EquipmentStatusAccepted> {
    return this.http
      .post<EquipmentStatusAccepted>(`${this.baseUrl}/${encodeURIComponent(id)}/status/refresh`, null)
      .pipe(unavailableAsItsOwnError());
  }

  refreshStatuses(ids: readonly string[]): Observable<EquipmentStatusAccepted> {
    return this.http
      .post<EquipmentStatusAccepted>(`${this.baseUrl}/status/refresh`, { ids })
      .pipe(unavailableAsItsOwnError());
  }

  refreshAllStatuses(): Observable<EquipmentSyncState> {
    return this.http
      .post<EquipmentSyncState>(`${this.baseUrl}/status/sync`, null)
      .pipe(unavailableAsItsOwnError());
  }

  syncState(): Observable<EquipmentSyncState> {
    return this.http
      .get<EquipmentSyncState>(`${this.baseUrl}/status/sync`)
      .pipe(unavailableAsItsOwnError());
  }

  statusEvents(): Observable<EquipmentStatusEvent> {
    return reconnectingServerEvents(this.http, `${API_URL}/api/events`).pipe(
      mergeMap((event) => {
        const known = toStatusEvent(event);
        return known ? of(known) : EMPTY;
      }),
    );
  }

  /** GET /api/equipments/{id}/reports */
  reportHistory(id: string, request: PageRequest): Observable<Page<EquipmentReport>> {
    return this.http
      .get<EquipmentReport[]>(`${this.baseUrl}/${encodeURIComponent(id)}/reports`, {
        params: pageParams(request),
        observe: 'response',
      })
      .pipe(map((response) => toPage(response, request)));
  }

  reportDocument(id: string, reportId: string): Observable<DownloadedFile> {
    return this.http
      .get(
        `${this.baseUrl}/${encodeURIComponent(id)}/reports/${encodeURIComponent(reportId)}/document`,
        { observe: 'response', responseType: 'blob' },
      )
      .pipe(map(toDownloadedFile));
  }

  reportArchive(id: string): Observable<DownloadedFile | null> {
    return this.http
      .get(`${this.baseUrl}/${encodeURIComponent(id)}/reports/archive`, {
        observe: 'response',
        responseType: 'blob',
      })
      .pipe(map((response) => (response.status === 204 ? null : toDownloadedFile(response))));
  }
}

function toStatusEvent(event: ServerEvent): EquipmentStatusEvent | null {
  switch (event.name) {
    case CONNECTION_OPENED_EVENT:
      return { kind: 'opened' };
    case RELOAD_EVENT:
      return { kind: 'reload' };
    case EQUIPMENT_REFRESHED_EVENT:
      return { kind: 'equipment', notice: JSON.parse(event.data) as EquipmentRefreshedNotice };
    case LOAD_PROGRESS_EVENT:
      return { kind: 'progress', state: JSON.parse(event.data) as EquipmentSyncState };
    case LOAD_FINISHED_EVENT:
      return { kind: 'finished', notice: JSON.parse(event.data) as LoadFinishedNotice };
    default:
      return null;
  }
}

function unavailableAsItsOwnError<T>(): MonoTypeOperatorFunction<T> {
  return catchError((error: unknown) =>
    throwError(() =>
      error instanceof HttpErrorResponse
      && error.status === 404
      && error.error?.code === STATUS_UNAVAILABLE_CODE
        ? new EquipmentStatusUnavailable()
        : error,
    ),
  );
}
