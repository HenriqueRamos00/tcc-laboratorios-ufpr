import { ChangeDetectionStrategy, Component, computed, input, model } from '@angular/core';
import { MatIconModule } from '@angular/material/icon';

import {
  STATUS_PILL_TONE_CLASS,
  type StatusPillTone,
} from '@shared/components/status-pill/status-pill.component';

export interface StatusFilterOption<T extends string = string> {
  readonly value: T | null;
  readonly label: string;
  readonly tone?: StatusPillTone;
  readonly count: number | null;
  readonly hiddenWhenEmpty?: boolean;
}

export const STATUS_FILTER_OUTLINE_CLASS =
  'border-lactec-line-control bg-lactec-paper text-lactec-ink';

export const STATUS_FILTER_SELECTED_CLASS =
  'ring-2 ring-lactec-ink ring-offset-2 ring-offset-lactec-surface';

const COUNT_FORMAT = new Intl.NumberFormat('pt-BR');

let nextHintId = 0;

@Component({
  selector: 'app-status-filter',
  standalone: true,
  imports: [MatIconModule],
  host: { class: 'block' },
  template: `
    <div
      role="group"
      class="flex flex-wrap gap-3"
      [attr.aria-label]="label()"
      [attr.aria-describedby]="hint() ? hintId : null"
    >
      @for (option of visible(); track option.value) {
        <button
          type="button"
          class="inline-flex min-h-11 grow cursor-pointer items-center gap-2 rounded-lg border px-3
                 py-2 text-left hover:shadow-md focus-visible:outline-2
                 focus-visible:outline-offset-4 focus-visible:outline-lactec-primary sm:grow-0"
          [class]="appearance(option)"
          [attr.aria-pressed]="isSelected(option)"
          [attr.aria-label]="describe(option)"
          (click)="toggle(option)"
        >
          <mat-icon class="icone-16 shrink-0" aria-hidden="true">{{
            isSelected(option) ? 'check_circle' : 'radio_button_unchecked'
          }}</mat-icon>
          <span class="grow text-xs font-semibold uppercase tracking-wide">{{ option.label }}</span>
          <span
            data-count
            class="inline-flex h-6 min-w-10 items-center justify-end text-base font-bold
                   leading-none tabular-nums"
          >
            @if (option.count !== null) {
              {{ format(option.count) }}
            } @else if (loading()) {
              <span
                data-count-placeholder
                class="block h-4 w-8 rounded-md bg-current opacity-40 motion-safe:animate-pulse"
              ></span>
            } @else {
              –
            }
          </span>
        </button>
      }
    </div>
    @if (hint(); as text) {
      <p class="m-0 mt-2 text-xs text-lactec-muted" [id]="hintId">{{ text }}</p>
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class StatusFilterComponent<T extends string = string> {
  readonly label = input.required<string>();
  readonly options = input.required<readonly StatusFilterOption<T>[]>();
  readonly singular = input.required<string>();
  readonly plural = input.required<string>();
  readonly loading = input(false);
  readonly hint = input<string>();

  readonly selected = model<T | null>(null);

  protected readonly hintId = `status-filter-hint-${nextHintId++}`;

  protected readonly visible = computed(() => {
    const selected = this.selected();

    return this.options().filter(
      (option) => !option.hiddenWhenEmpty || (option.count ?? 0) > 0 || option.value === selected,
    );
  });

  protected isSelected(option: StatusFilterOption<T>): boolean {
    return option.value === this.selected();
  }

  protected appearance(option: StatusFilterOption<T>): string {
    const tone = option.tone
      ? `border-transparent ${STATUS_PILL_TONE_CLASS[option.tone]}`
      : STATUS_FILTER_OUTLINE_CLASS;

    return this.isSelected(option) ? `${tone} ${STATUS_FILTER_SELECTED_CLASS}` : tone;
  }

  protected format(count: number): string {
    return COUNT_FORMAT.format(count);
  }

  protected describe(option: StatusFilterOption<T>): string {
    if (option.count === null) {
      return `${option.label}: ${this.loading() ? 'carregando quantidade' : 'quantidade indisponível'}`;
    }

    return `${option.label}: ${this.format(option.count)} ${option.count === 1 ? this.singular() : this.plural()}`;
  }

  protected toggle(option: StatusFilterOption<T>): void {
    this.selected.set(this.isSelected(option) ? null : option.value);
  }
}
