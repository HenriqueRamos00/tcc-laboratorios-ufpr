import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

import { EquipamentoSituacao, EQUIPAMENTO_SITUACOES } from '@/app/model/equipamento';

const CORES: Record<EquipamentoSituacao, string> = {
  'nao-conforme': 'bg-red-100 text-red-900',
  alerta: 'bg-amber-100 text-amber-900',
  normal: 'bg-emerald-100 text-emerald-900',
  'sem-laudo': 'bg-slate-100 text-slate-700',
  'sem-classificacao': 'bg-slate-100 text-slate-700',
};

/** Rótulo da situação do equipamento pelos laudos publicados; só exibe, não edita. */
@Component({
  selector: 'app-situacao-equipamento',
  standalone: true,
  template: `<span class="inline-flex rounded-full px-2.5 py-1 text-xs font-semibold" [class]="cores()">{{ rotulo() }}</span>`,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SituacaoEquipamentoComponent {
  readonly situacao = input.required<EquipamentoSituacao>();
  readonly rotulo = computed(() =>
    EQUIPAMENTO_SITUACOES.find((item) => item.value === this.situacao())?.label ?? this.situacao());
  readonly cores = computed(() => CORES[this.situacao()] ?? CORES['sem-classificacao']);
}
