import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { MatIconModule } from '@angular/material/icon';

@Component({
  selector: 'app-info-notice',
  standalone: true,
  imports: [MatIconModule],
  host: { class: 'block' },
  template: `
    <div
      role="status"
      class="flex gap-3 rounded-lg border border-lactec-info-line bg-lactec-info-surface px-4 py-3
             text-lactec-primary-strong"
    >
      <mat-icon class="icone-20 flex-none" aria-hidden="true">info</mat-icon>
      <div class="text-lactec-ink-soft">
        <p class="m-0 mb-1 font-semibold text-lactec-ink">{{ title() }}</p>
        <p class="m-0 text-sm">{{ text() }}</p>
      </div>
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class InfoNoticeComponent {
  readonly title = input.required<string>();
  readonly text = input.required<string>();
}
