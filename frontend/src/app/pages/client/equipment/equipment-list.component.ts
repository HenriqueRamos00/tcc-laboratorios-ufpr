import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { MatIconModule } from '@angular/material/icon';
import { RouterLink } from '@angular/router';
import {
  auditTime,
  catchError,
  debounceTime,
  distinctUntilChanged,
  EMPTY,
  filter,
  map,
  merge,
  skip,
  Subject,
  type Subscription,
  switchMap,
  tap,
} from 'rxjs';

import { DataTableActionsDirective } from '@shared/components/data-table/data-table-actions.directive';
import { DataTableCellDirective } from '@shared/components/data-table/data-table-cell.directive';
import { DataTableComponent } from '@shared/components/data-table/data-table.component';
import {
  isMeasured,
  sameQuery,
  unmeasuredQuery,
  type DataTableColumn,
} from '@shared/components/data-table/data-table.model';
import { EmptyStateComponent } from '@shared/components/empty-state/empty-state.component';
import {
  EquipmentStatusComponent,
  equipmentStatusTone,
} from '@shared/components/equipment-status/equipment-status.component';
import { PageHeaderComponent } from '@shared/components/page-header/page-header.component';
import { SearchFieldComponent } from '@shared/components/search-field/search-field.component';
import {
  StatusFilterComponent,
  type StatusFilterOption,
} from '@shared/components/status-filter/status-filter.component';

import {
  EQUIPMENT_STATUS_LABEL,
  EQUIPMENT_STATUS_ORDER,
  type Equipment,
  type EquipmentOverallStatus,
  type EquipmentRefreshedNotice,
  type EquipmentStatusCounts,
  type EquipmentSyncState,
} from '@/app/model/equipment';
import {
  EQUIPMENT_SEARCH_MAX_LENGTH,
  EquipmentsService,
  type EquipmentStatusEvent,
  EquipmentStatusUnavailable,
  STATUS_BATCH_LIMIT,
} from '@/app/services/equipments.service';
import { LoginService } from '@/app/services/login.service';

import { registerPageTour } from '@/app/services/tour.service';
import { equipmentListTour } from './equipment-list.tour';

export const SEARCH_DEBOUNCE_MS = 300;

export const STATUS_COUNT_REFRESH_MS = 2000;

const NOT_REPORTED = 'Não informado';

const COLUMNS: readonly DataTableColumn<Equipment>[] = [
  {
    key: 'serialNumber',
    header: 'Número de série',
    value: (equipment) => equipment.serialNumber ?? NOT_REPORTED,
  },
  { key: 'tag', header: 'TAG', value: (equipment) => equipment.equipmentTag ?? equipment.tag },
  {
    key: 'type',
    header: 'Tipo de equipamento',
    value: (equipment) => equipment.type ?? NOT_REPORTED,
  },
  { key: 'reportCount', header: 'Relatórios', value: (equipment) => equipment.reportCount },
  { key: 'status', header: 'Situação' },
];

@Component({
  selector: 'app-client-equipamentos',
  standalone: true,
  imports: [
    RouterLink,
    MatIconModule,
    PageHeaderComponent,
    SearchFieldComponent,
    EmptyStateComponent,
    DataTableComponent,
    DataTableActionsDirective,
    DataTableCellDirective,
    EquipmentStatusComponent,
    StatusFilterComponent,
  ],
  templateUrl: './equipment-list.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class EquipmentListComponent {
  private readonly equipments = inject(EquipmentsService);
  private readonly login = inject(LoginService);
  private readonly destroyRef = inject(DestroyRef);

  private readonly reloads = new Subject<boolean>();
  private readonly recounts = new Subject<void>();
  private events: Subscription | null = null;
  private answerOutdated = false;
  private counting = false;

  protected readonly columns = COLUMNS;
  protected readonly statusFilter = signal<EquipmentOverallStatus | null>(null);
  protected readonly statusCounts = signal<EquipmentStatusCounts | null>(null);
  protected readonly countsLoading = signal(true);
  protected readonly filterUnavailable = signal(false);
  protected readonly pending = signal<ReadonlySet<string>>(new Set());
  protected readonly refreshFailed = signal<ReadonlySet<string>>(new Set());
  protected readonly sync = signal<EquipmentSyncState | null>(null);
  protected readonly askingAll = signal(false);
  protected readonly syncAllFailed = signal(false);
  protected readonly refreshUnavailable = signal(false);
  protected readonly searchMaxLength = EQUIPMENT_SEARCH_MAX_LENGTH;
  protected readonly query = signal(unmeasuredQuery());
  protected readonly total = signal(0);
  protected readonly searchTerm = signal('');
  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  protected readonly unavailable = signal(false);
  protected readonly equipmentList = signal<readonly Equipment[]>([]);

  private readonly appliedSearch = signal('');
  private readonly fullTotal = signal<{ readonly search: string; readonly total: number } | null>(null);

  private readonly request = computed(() => ({
    ...this.query(),
    search: this.appliedSearch(),
    status: this.statusFilter(),
  }));

  protected readonly filterOptions = computed<readonly StatusFilterOption<EquipmentOverallStatus>[]>(
    () => {
      const counts = this.statusCounts();
      const full = this.fullTotal();

      return [
        { value: null, label: 'Todos', count: full?.search === this.appliedSearch() ? full.total : null },
        ...EQUIPMENT_STATUS_ORDER.map((value) => ({
          value,
          label: EQUIPMENT_STATUS_LABEL[value],
          tone: equipmentStatusTone(value),
          count: counts?.[value] ?? null,
          hiddenWhenEmpty: value === 'sem-classificacao',
        })),
      ];
    },
  );

  protected readonly filterLoading = computed(() => this.countsLoading() || this.loading());

  protected readonly syncBusy = computed(() => this.askingAll() || this.sync() !== null);

  protected readonly syncLabel = computed(() => {
    const sync = this.sync();

    if (!sync) return 'Atualizar';

    return sync.total > 0 ? `Atualizando… ${sync.done} de ${sync.total}` : 'Atualizando…';
  });

  protected readonly emptyDescription = computed(() => {
    if (this.statusFilter()) {
      return 'Só entram neste filtro os equipamentos que já tiveram os laudos lidos. Os demais aparecem na lista sem filtro e são atualizados ao serem exibidos.';
    }

    return this.appliedSearch() ? 'Revise o número de série ou a TAG informada.' : undefined;
  });

  protected readonly trackById = (equipment: Equipment): string => equipment.id;

  constructor() {
    registerPageTour(equipmentListTour);

    toObservable(this.searchTerm)
      .pipe(
        skip(1),
        map((term) => term.trim()),
        debounceTime(SEARCH_DEBOUNCE_MS),
        distinctUntilChanged(),
        takeUntilDestroyed(),
      )
      .subscribe((term) => {
        this.appliedSearch.set(term);
        this.query.update((current) => ({ ...current, page: 1 }));
      });

    const searched = toObservable(this.appliedSearch).pipe(
      distinctUntilChanged(),
      tap(() => {
        this.statusCounts.set(null);
        this.countsLoading.set(true);
      }),
    );

    const conferred = merge(this.reloads, this.recounts.pipe(auditTime(STATUS_COUNT_REFRESH_MS))).pipe(
      map(() => this.appliedSearch()),
    );

    merge(searched, conferred)
      .pipe(
        filter(() => !this.filterUnavailable()),
        tap(() => (this.counting = true)),
        switchMap((search) =>
          this.equipments.statusCounts(search).pipe(
            catchError((error: unknown) => {
              if (error instanceof EquipmentStatusUnavailable) this.dropTheFilter();

              this.counting = false;
              this.countsLoading.set(false);
              return EMPTY;
            }),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((counts) => {
        this.counting = false;
        this.statusCounts.set(counts);
        this.countsLoading.set(false);
      });

    const chosen = toObservable(this.request).pipe(
      filter((request) => isMeasured(request)),
      distinctUntilChanged(
        (previous, current) =>
          sameQuery(previous, current)
          && previous.search === current.search
          && previous.status === current.status,
      ),
      map((request) => ({ request, silent: false, ask: true })),
    );

    const reloaded = this.reloads.pipe(
      filter(() => !this.loading()),
      map((ask) => ({ request: this.request(), silent: true, ask })),
      filter(({ request }) => isMeasured(request)),
    );

    merge(chosen, reloaded)
      .pipe(
        tap(({ silent }) => {
          if (silent) return;

          this.loading.set(true);
          this.failed.set(false);
          this.unavailable.set(false);
        }),
        switchMap(({ request, silent, ask }) =>
          this.equipments.list(request).pipe(
            map((result) => ({ result, ask, request })),
            catchError((error: unknown) => {
              if (!silent) {
                this.unavailable.set(error instanceof HttpErrorResponse && error.status === 501);
                this.failed.set(true);
              }

              this.loading.set(false);
              return EMPTY;
            }),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe(({ result, ask, request }) => {
        this.equipmentList.set(result.items);
        this.total.set(result.total);
        this.loading.set(false);

        if (!request.status) this.fullTotal.set({ search: request.search, total: result.total });

        this.pending.update((current) =>
          withoutAll(
            current,
            result.items.filter((equipment) => equipment.status).map((equipment) => equipment.id),
          ),
        );

        if (result.items.some((equipment) => equipment.status !== undefined)) this.watch();
        if (ask) this.askVisible();
      });
  }

  protected syncAll(): void {
    if (this.syncBusy()) return;

    this.askingAll.set(true);
    this.answerOutdated = false;
    this.syncAllFailed.set(false);
    this.watch();

    this.equipments
      .refreshAllStatuses()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (state) => {
          this.askingAll.set(false);

          if (this.answerOutdated) {
            this.askTheState();
            return;
          }

          this.sync.set(state.running ? state : null);

          // Sem carga em andamento não virá evento de fim: a situação já está em dia (com o
          // Spring ela é calculada na própria consulta). Atualizar é então reler a lista e
          // as contagens.
          if (!state.running) this.reloads.next(false);
        },
        error: (error: unknown) => {
          this.askingAll.set(false);

          if (error instanceof EquipmentStatusUnavailable) {
            this.becomeUnavailable();
            return;
          }

          this.syncAllFailed.set(true);
        },
      });
  }

  private watch(): void {
    if (this.events || this.refreshUnavailable() || !this.login.isLactecSession()) return;

    this.events = this.equipments
      .statusEvents()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((event) => this.receive(event));
  }

  private receive(event: EquipmentStatusEvent): void {
    switch (event.kind) {
      case 'opened':
      case 'reload':
        this.answerOutdated = this.askingAll();
        this.askTheState();
        this.reloads.next(true);
        break;
      case 'equipment':
        this.settle(event.notice);
        break;
      case 'progress':
        this.sync.set(event.state.running ? event.state : null);
        break;
      case 'finished':
        this.answerOutdated = this.askingAll();
        this.sync.set(null);
        this.syncAllFailed.set(event.notice.status === 'failure');
        this.reloads.next(true);
        break;
    }
  }

  private askTheState(): void {
    if (this.askingAll()) return;

    this.equipments
      .syncState()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (state) => {
          if (!this.askingAll()) this.sync.set(state.running ? state : null);
        },
        error: (error: unknown) => {
          if (error instanceof EquipmentStatusUnavailable) this.becomeUnavailable();
        },
      });
  }

  private askVisible(): void {
    if (this.refreshUnavailable()) return;

    const failed = this.refreshFailed();
    const ids = this.equipmentList()
      .filter((equipment) => equipment.status === null && !failed.has(equipment.id))
      .map((equipment) => equipment.id);

    for (let start = 0; start < ids.length; start += STATUS_BATCH_LIMIT) {
      this.askTheBatch(ids.slice(start, start + STATUS_BATCH_LIMIT));
    }
  }

  private askTheBatch(ids: readonly string[]): void {
    this.pending.update((current) => new Set([...current, ...ids]));

    this.equipments
      .refreshStatuses(ids)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (answer) => {
          const queued = new Set(answer.pending);
          const settled = ids.filter((id) => !queued.has(id));

          if (settled.length === 0) return;

          this.pending.update((current) => withoutAll(current, settled));
          this.reloads.next(false);
        },
        error: (error: unknown) => {
          this.pending.update((current) => withoutAll(current, ids));

          if (error instanceof EquipmentStatusUnavailable) this.becomeUnavailable();
        },
      });
  }

  private settle(notice: EquipmentRefreshedNotice): void {
    const row = notice.row;
    const status = row?.status;

    this.pending.update((current) => without(current, notice.id));

    if (!row || !status) {
      if (notice.failed) this.refreshFailed.update((current) => new Set(current).add(notice.id));
      return;
    }

    this.refreshFailed.update((current) => without(current, notice.id));
    this.equipmentList.update((list) =>
      list.map((equipment) => (equipment.id === notice.id ? { ...equipment, status } : equipment)),
    );

    if (!notice.current || notice.previous === notice.current) return;

    this.count(notice.previous, notice.current);
    this.place(row, notice.previous, notice.current);
  }

  private count(previous: EquipmentOverallStatus | null, current: EquipmentOverallStatus): void {
    if (this.appliedSearch()) {
      this.recounts.next();
      return;
    }

    if (this.counting) this.recounts.next();

    this.statusCounts.update((counts) =>
      counts
        ? {
            ...counts,
            ...(previous ? { [previous]: Math.max(0, counts[previous] - 1) } : {}),
            [current]: counts[current] + 1,
          }
        : counts,
    );
  }

  private place(
    row: Equipment,
    previous: EquipmentOverallStatus | null,
    current: EquipmentOverallStatus,
  ): void {
    const chosen = this.statusFilter();

    if (!chosen || this.appliedSearch() || this.loading()) return;

    if (previous === chosen) {
      this.total.update((total) => Math.max(0, total - 1));
      return;
    }

    if (current !== chosen) return;

    this.total.update((total) => total + 1);

    const { page, pageSize } = this.query();
    const list = this.equipmentList();

    if (list.length >= pageSize || list.some((equipment) => equipment.id === row.id)) return;

    const position = positionOf(row, list);

    if (position === 0 && page > 1) return;

    this.equipmentList.set([...list.slice(0, position), row, ...list.slice(position)]);
  }

  private becomeUnavailable(): void {
    this.refreshUnavailable.set(true);
    this.pending.set(new Set());
    this.sync.set(null);
    this.events?.unsubscribe();
  }

  private dropTheFilter(): void {
    this.filterUnavailable.set(true);

    if (this.statusFilter()) this.chooseStatus(null);
  }

  protected chooseStatus(chosen: EquipmentOverallStatus | null): void {
    this.statusFilter.set(chosen);
    this.query.update((current) => ({ ...current, page: 1 }));
  }

  protected refresh(equipment: Equipment): void {
    const id = equipment.id;

    if (this.pending().has(id)) return;

    this.pending.update((current) => new Set(current).add(id));
    this.refreshFailed.update((current) => without(current, id));
    this.watch();

    this.equipments
      .refreshStatus(id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (answer) => {
          if (!answer.pending.includes(id)) this.failRefresh(id);
        },
        error: (error: unknown) => {
          if (error instanceof EquipmentStatusUnavailable) {
            this.becomeUnavailable();
            return;
          }

          this.failRefresh(id);
        },
      });
  }

  private failRefresh(id: string): void {
    this.pending.update((current) => without(current, id));
    this.refreshFailed.update((current) => new Set(current).add(id));
  }
}

function positionOf(row: Equipment, list: readonly Equipment[]): number {
  const key = row.status?.sortKey ?? '';
  const after = list.findIndex((equipment) => (equipment.status?.sortKey ?? '') > key);

  return after === -1 ? list.length : after;
}

function withoutAll(ids: ReadonlySet<string>, gone: readonly string[]): ReadonlySet<string> {
  const rest = new Set(ids);
  for (const id of gone) rest.delete(id);
  return rest;
}

function without(ids: ReadonlySet<string>, id: string): ReadonlySet<string> {
  const rest = new Set(ids);
  rest.delete(id);
  return rest;
}
