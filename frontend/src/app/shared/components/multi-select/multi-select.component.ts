import { A11yModule } from '@angular/cdk/a11y';
import { OverlayModule } from '@angular/cdk/overlay';
import { ChangeDetectionStrategy, Component, computed, input, model, signal } from '@angular/core';

export interface MultiSelectOption<T extends string = string> {
  readonly value: T;
  readonly label: string;
}

let nextMultiSelectId = 0;

@Component({
  selector: 'app-multi-select',
  standalone: true,
  imports: [A11yModule, OverlayModule],
  host: { class: 'block' },
  template: `
    <div class="flex w-fit flex-wrap items-center gap-2 text-sm text-lactec-muted">
      <span [id]="labelId">{{ label() }}</span>
      <button
        type="button"
        cdkOverlayOrigin
        #origin="cdkOverlayOrigin"
        class="inline-flex h-10 items-center gap-2 rounded-lg border border-lactec-line-control
               bg-lactec-paper px-3 text-sm text-lactec-ink hover:border-lactec-muted
               focus:border-lactec-primary focus:outline-none focus:ring-1 focus:ring-lactec-primary"
        aria-haspopup="dialog"
        [attr.aria-expanded]="open()"
        [attr.aria-controls]="open() ? panelId : null"
        [attr.aria-labelledby]="labelId + ' ' + summaryId"
        (click)="toggleOpen()"
      >
        <span [id]="summaryId">{{ summary() }}</span>
        <svg
          class="h-4 w-4 text-lactec-ink"
          [class.rotate-180]="open()"
          width="16"
          height="16"
          viewBox="0 0 20 20"
          fill="currentColor"
          aria-hidden="true"
        >
          <path
            fill-rule="evenodd"
            d="M5.23 7.21a.75.75 0 0 1 1.06.02L10 11.06l3.71-3.83a.75.75 0 1 1 1.08 1.04l-4.25 4.39a.75.75 0 0 1-1.08 0L5.21 8.27a.75.75 0 0 1 .02-1.06Z"
            clip-rule="evenodd"
          />
        </svg>
      </button>
    </div>

    <ng-template
      cdkConnectedOverlay
      cdkConnectedOverlayHasBackdrop
      cdkConnectedOverlayBackdropClass="cdk-overlay-transparent-backdrop"
      [cdkConnectedOverlayOrigin]="origin"
      [cdkConnectedOverlayOpen]="open()"
      [cdkConnectedOverlayOffsetY]="4"
      (backdropClick)="close()"
      (detach)="close()"
    >
      <div
        role="dialog"
        cdkTrapFocus
        cdkTrapFocusAutoCapture
        class="min-w-56 rounded-lg border border-lactec-line bg-lactec-paper p-2 shadow-lg"
        [id]="panelId"
        [attr.aria-labelledby]="labelId"
      >
        <ul class="m-0 list-none p-0">
          @for (option of options(); track option.value) {
            <li>
              <label
                class="flex min-h-11 cursor-pointer items-center gap-3 rounded-md px-2 text-sm
                       text-lactec-ink hover:bg-lactec-surface
                       focus-within:bg-lactec-surface"
              >
                <input
                  type="checkbox"
                  class="h-4 w-4 cursor-pointer accent-lactec-primary"
                  [checked]="isSelected(option.value)"
                  (change)="toggle(option.value)"
                />
                {{ option.label }}
              </label>
            </li>
          }
        </ul>
      </div>
    </ng-template>
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class MultiSelectComponent<T extends string = string> {
  readonly label = input.required<string>();
  readonly options = input.required<readonly MultiSelectOption<T>[]>();
  readonly selected = model<readonly T[]>([]);
  readonly allLabel = input('Todos');
  readonly noneLabel = input('Nenhum');

  private readonly id = nextMultiSelectId++;

  protected readonly labelId = `multi-select-label-${this.id}`;
  protected readonly summaryId = `multi-select-summary-${this.id}`;
  protected readonly panelId = `multi-select-panel-${this.id}`;

  protected readonly open = signal(false);

  protected readonly summary = computed(() => {
    const options = this.options();
    const chosen = options.filter((option) => this.selected().includes(option.value));
    if (chosen.length === 0) return this.noneLabel();
    if (chosen.length === options.length) return this.allLabel();
    return chosen.length === 1 ? chosen[0].label : `${chosen.length} de ${options.length}`;
  });

  protected isSelected(value: T): boolean {
    return this.selected().includes(value);
  }

  protected toggle(value: T): void {
    const chosen = new Set(this.selected());
    if (!chosen.delete(value)) chosen.add(value);
    this.selected.set(
      this.options()
        .map((option) => option.value)
        .filter((option) => chosen.has(option)),
    );
  }

  protected toggleOpen(): void {
    this.open.update((open) => !open);
  }

  protected close(): void {
    this.open.set(false);
  }
}
