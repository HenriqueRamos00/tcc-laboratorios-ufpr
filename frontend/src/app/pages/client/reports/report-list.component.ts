import { ChangeDetectionStrategy, Component, computed, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { catchError, distinctUntilChanged, EMPTY, filter, of, switchMap, tap } from 'rxjs';
import { NgClass } from '@angular/common';
import { MatIconModule } from '@angular/material/icon';
import { RouterLink } from '@angular/router';

import {
  isMeasured,
  sameQuery,
  unmeasuredQuery,
  type DataTableQuery,
} from '@shared/components/data-table/data-table.model';
import { EmptyStateComponent } from '@shared/components/empty-state/empty-state.component';
import { PageHeaderComponent } from '@shared/components/page-header/page-header.component';
import { SearchFieldComponent } from '@shared/components/search-field/search-field.component';
import { PaginationComponent } from '@shared/components/pagination/pagination.component';
import { LoadingRegionComponent } from '@shared/components/skeleton/loading-region.component';
import { QuoteCardSkeletonComponent } from '@shared/components/skeleton/quote-card-skeleton.component';
import { skeletonIndexes } from '@shared/components/skeleton/table-skeleton.component';

import {
  badgeFor,
  type DisplayedQuote,
  type StatusBadge,
  toDisplayedQuote,
} from '@/app/model/quote-presentation';
import { DEFAULT_PAGE_SIZE } from '@/app/model/page';
import type { Report } from '@/app/model/report';
import { QuotesService } from '@/app/services/quotes.service';
import { ReportsService } from '@/app/services/reports.service';

import { ReportTableComponent } from './report-table/report-table.component';

import { registerPageTour } from '@/app/services/tour.service';
import { reportListTour } from './report-list.tour';

// A tela tem dois jeitos de achar um laudo, e nenhum dos dois acompanha etapa:
// quem já sabe o que procura varre todos os laudos publicados; quem veio pelo
// orçamento escolhe o orçamento e entra só nos laudos dele.
type ReportsTab = 'reports' | 'quotes';

const CARD_PLACEHOLDER_COUNT = 3;

interface ReportRequest {
  readonly query: DataTableQuery;
  readonly laboratory: string | null;
}

function sameRequest(left: ReportRequest, right: ReportRequest): boolean {
  return sameQuery(left.query, right.query) && left.laboratory === right.laboratory;
}

@Component({
  selector: 'app-client-relatorios',
  standalone: true,
  imports: [
    NgClass,
    RouterLink,
    MatIconModule,
    PageHeaderComponent,
    SearchFieldComponent,
    EmptyStateComponent,
    PaginationComponent,
    ReportTableComponent,
    LoadingRegionComponent,
    QuoteCardSkeletonComponent,
  ],
  templateUrl: './report-list.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReportListComponent {
  private readonly reportsService = inject(ReportsService);
  private readonly quotesService = inject(QuotesService);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly activeTab = signal<ReportsTab>('reports');

  protected readonly reportSearch = signal('');
  protected readonly laboratories = signal<readonly string[]>([]);
  protected readonly laboratoryFilter = signal<string | null>(null);
  protected readonly quoteSearch = signal('');

  protected readonly quotePageSize = DEFAULT_PAGE_SIZE;
  protected readonly cardPlaceholders = skeletonIndexes(CARD_PLACEHOLDER_COUNT);
  protected readonly reportQuery = signal(unmeasuredQuery());
  protected readonly reportTotal = signal(0);
  protected readonly reportsLoading = signal(true);
  protected readonly reports = signal<readonly Report[]>([]);
  protected readonly quotesWithReport = signal<readonly DisplayedQuote[] | null>(null);
  // Os orçamentos vêm paginados da API; a aba mostra os da página carregada que
  // já têm laudo publicado, e a paginação percorre os demais.
  protected readonly quotePage = signal(1);
  protected readonly quoteTotal = signal(0);
  protected readonly quotesLoading = signal(true);
  protected readonly reportsFailed = signal(false);
  protected readonly quotesFailed = signal(false);

  protected readonly visibleReports = computed(() => {
    const list = this.reports();
    const term = this.reportSearch().trim().toLowerCase();
    if (!term) return list;
    return list.filter((report) =>
      [report.identification, report.requestNumber, report.quoteCode].some((value) =>
        (value ?? '').toLowerCase().includes(term),
      ),
    );
  });

  protected readonly reportEmptyDescription = computed(() => {
    if (this.reportSearch().trim()) return 'Revise o termo informado na busca.';
    return this.laboratoryFilter() ? 'Não há relatórios publicados deste laboratório.' : undefined;
  });

  private readonly reportRequest = computed<ReportRequest>(() => ({
    query: this.reportQuery(),
    laboratory: this.laboratoryFilter(),
  }));

  protected readonly visibleQuotes = computed(() => {
    const list = this.quotesWithReport() ?? [];
    const term = this.quoteSearch().trim().toLowerCase();
    if (!term) return list;
    return list.filter(
      (quote) =>
        quote.code.toLowerCase().includes(term) ||
        quote.proposalName.toLowerCase().includes(term) ||
        quote.company.toLowerCase().includes(term),
    );
  });

  constructor() {
    registerPageTour(reportListTour);

    this.reportsService
      .laboratories()
      .pipe(
        catchError(() => of<readonly string[]>([])),
        takeUntilDestroyed(),
      )
      .subscribe((laboratories) =>
        this.laboratories.set([...laboratories].sort((left, right) => left.localeCompare(right, 'pt-BR'))),
      );

    toObservable(this.reportRequest)
      .pipe(
        filter((request) => isMeasured(request.query)),
        distinctUntilChanged(sameRequest),
        tap(() => {
          this.reportsLoading.set(true);
          this.reportsFailed.set(false);
        }),
        switchMap(({ query, laboratory }) =>
          this.reportsService.list(laboratory ? { ...query, laboratory } : query).pipe(
            catchError(() => {
              this.reportsFailed.set(true);
              this.reportsLoading.set(false);
              return EMPTY;
            }),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((result) => {
        this.reports.set(result.items);
        this.reportTotal.set(result.total);
        this.reportsLoading.set(false);
      });

    toObservable(this.quotePage)
      .pipe(
        tap(() => {
          this.quotesLoading.set(true);
          this.quotesFailed.set(false);
        }),
        switchMap((page) =>
          this.quotesService.list({ page, pageSize: this.quotePageSize }).pipe(
            catchError(() => {
              this.quotesFailed.set(true);
              this.quotesLoading.set(false);
              return EMPTY;
            }),
          ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((result) => {
        this.quotesWithReport.set(
          result.items
            .map(toDisplayedQuote)
            .filter((quote) => quote.status === 'relatorio-publicado'),
        );
        this.quoteTotal.set(result.total);
        this.quotesLoading.set(false);
      });
  }

  protected goToQuotePage(page: number): void {
    this.quotePage.set(page);
  }

  protected chooseLaboratory(event: Event): void {
    const chosen = (event.target as HTMLSelectElement).value || null;
    if (chosen === this.laboratoryFilter()) return;
    this.laboratoryFilter.set(chosen);
    this.reportQuery.update((query) => ({ ...query, page: 1 }));
  }

  protected selectTab(tab: ReportsTab): void {
    this.activeTab.set(tab);
  }

  protected badgeFor(status: DisplayedQuote['status']): StatusBadge {
    return badgeFor(status);
  }
}
