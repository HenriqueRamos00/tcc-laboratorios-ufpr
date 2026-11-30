import { computed, Injectable, signal } from '@angular/core';

import {
  ALL_DIAGNOSTIC_METHODS,
  type DiagnosticMethodKey,
} from '@/app/model/diagnostic-method-choice';

@Injectable({ providedIn: 'root' })
export class DiagnosticMethodChoiceService {
  private readonly chosen = signal<readonly DiagnosticMethodKey[]>(ALL_DIAGNOSTIC_METHODS);

  readonly selected = this.chosen.asReadonly();

  readonly shown = computed<ReadonlySet<DiagnosticMethodKey>>(() => new Set(this.chosen()));

  choose(methods: readonly DiagnosticMethodKey[]): void {
    this.chosen.set(ALL_DIAGNOSTIC_METHODS.filter((method) => methods.includes(method)));
  }
}
