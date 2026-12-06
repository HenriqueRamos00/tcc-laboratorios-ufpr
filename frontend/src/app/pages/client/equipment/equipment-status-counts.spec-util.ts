import { HttpErrorResponse, HttpResponse, type HttpInterceptorFn } from '@angular/common/http';
import { type Observable, of, Subject, switchMap, throwError } from 'rxjs';

import { API_URL } from '@/app/environment/env';
import type { EquipmentStatusCounts } from '@/app/model/equipment';

export const STATUS_COUNTS_URL = `${API_URL}/api/equipments/status/counts`;

export const NO_STATUS_COUNTS: EquipmentStatusCounts = {
  'nao-conforme': 0,
  alerta: 0,
  normal: 0,
  'sem-laudo': 0,
  'sem-classificacao': 0,
};

export interface StatusCountsFailure {
  readonly status: number;
  readonly code: string;
}

export class StatusCountsStub {
  readonly searches: (string | null)[] = [];

  answer: EquipmentStatusCounts | StatusCountsFailure = NO_STATUS_COUNTS;

  held: Subject<void> | null = null;

  readonly interceptor: HttpInterceptorFn = (request, next) => {
    if (request.url !== STATUS_COUNTS_URL) return next(request);

    this.searches.push(request.params.get('search'));

    return this.held ? this.held.pipe(switchMap(() => this.answered(request.url))) : this.answered(request.url);
  };

  hold(): void {
    this.held = new Subject<void>();
  }

  release(): void {
    const held = this.held;

    this.held = null;
    held?.next();
    held?.complete();
  }

  private answered(url: string): Observable<HttpResponse<EquipmentStatusCounts>> {
    const answer = this.answer;

    return 'status' in answer
      ? throwError(
          () =>
            new HttpErrorResponse({
              status: answer.status,
              error: { code: answer.code },
              url,
            }),
        )
      : of(new HttpResponse({ status: 200, body: answer }));
  }
}
