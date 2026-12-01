import { type ComponentFixture, TestBed } from '@angular/core/testing';

import { STATUS_PILL_TONE_CLASS } from '@shared/components/status-pill/status-pill.component';

import {
  STATUS_FILTER_OUTLINE_CLASS,
  STATUS_FILTER_SELECTED_CLASS,
  StatusFilterComponent,
  type StatusFilterOption,
} from './status-filter.component';

const OPCOES: readonly StatusFilterOption[] = [
  { value: null, label: 'Todos', count: 252 },
  { value: 'nao-conforme', label: 'Não conforme', tone: 'nao-conforme', count: 60 },
  { value: 'alerta', label: 'Alerta', tone: 'alerta', count: 12 },
  { value: 'normal', label: 'Normal', tone: 'normal', count: 1 },
  { value: 'sem-laudo', label: 'Sem resultado', tone: 'neutro', count: 1180 },
  { value: 'sem-classificacao', label: 'Sem classificação', tone: 'neutro', count: 0, hiddenWhenEmpty: true },
];

type Tela = ComponentFixture<StatusFilterComponent>;

function montar(entradas: Record<string, unknown> = {}): Tela {
  const fixture = TestBed.createComponent(StatusFilterComponent);
  fixture.componentRef.setInput('label', 'Filtrar equipamentos pela situação');
  fixture.componentRef.setInput('singular', 'equipamento');
  fixture.componentRef.setInput('plural', 'equipamentos');
  fixture.componentRef.setInput('options', OPCOES);
  for (const [nome, valor] of Object.entries(entradas)) {
    fixture.componentRef.setInput(nome, valor);
  }
  fixture.detectChanges();
  return fixture;
}

function botoes(fixture: Tela): HTMLButtonElement[] {
  return Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('button'));
}

function botao(fixture: Tela, rotulo: string): HTMLButtonElement {
  return botoes(fixture).find((opcao) =>
    opcao.getAttribute('aria-label')?.startsWith(`${rotulo}:`),
  ) as HTMLButtonElement;
}

function apertados(fixture: Tela): (string | null)[] {
  return botoes(fixture)
    .filter((opcao) => opcao.getAttribute('aria-pressed') === 'true')
    .map((opcao) => opcao.getAttribute('aria-label'));
}

function semOpcao(valor: string): readonly StatusFilterOption[] {
  return OPCOES.map((opcao) => (opcao.value === valor ? { ...opcao, count: null } : opcao));
}

describe('StatusFilterComponent', () => {
  it('é um grupo de botões com o rótulo à esquerda, a quantidade à direita e o nome que diz as duas coisas', () => {
    const fixture = montar();
    const grupo = (fixture.nativeElement as HTMLElement).querySelector('[role="group"]');

    expect(grupo?.getAttribute('aria-label')).toBe('Filtrar equipamentos pela situação');
    expect(botoes(fixture).map((opcao) => opcao.getAttribute('aria-label'))).toEqual([
      'Todos: 252 equipamentos',
      'Não conforme: 60 equipamentos',
      'Alerta: 12 equipamentos',
      'Normal: 1 equipamento',
      'Sem resultado: 1.180 equipamentos',
    ]);

    const alerta = botao(fixture, 'Alerta');
    const partes = Array.from(alerta.children).map((parte) => parte.textContent?.trim());

    expect(alerta.type).toBe('button');
    expect(partes).toEqual(['radio_button_unchecked', 'Alerta', '12']);
    expect(alerta.querySelector('mat-icon')?.getAttribute('aria-hidden')).toBe('true');
    expect(alerta.querySelector('[data-count]')?.classList).toContain('tabular-nums');
  });

  it('pinta cada botão com o par de cores da pílula da tabela, e o Todos fica em contorno', () => {
    const fixture = montar();

    for (const [rotulo, tom] of [
      ['Não conforme', 'nao-conforme'],
      ['Alerta', 'alerta'],
      ['Normal', 'normal'],
      ['Sem resultado', 'neutro'],
    ] as const) {
      for (const classe of STATUS_PILL_TONE_CLASS[tom].split(' ')) {
        expect(botao(fixture, rotulo).classList).toContain(classe);
      }
    }

    for (const classe of STATUS_FILTER_OUTLINE_CLASS.split(' ')) {
      expect(botao(fixture, 'Todos').classList).toContain(classe);
    }
  });

  it('tem alvo de toque de 44px, quebra de linha e foco visível', () => {
    const fixture = montar();
    const grupo = (fixture.nativeElement as HTMLElement).querySelector('[role="group"]');

    expect(grupo?.classList).toContain('flex-wrap');
    for (const opcao of botoes(fixture)) {
      expect(opcao.classList).toContain('min-h-11');
      expect(opcao.classList).toContain('focus-visible:outline-2');
      expect(opcao.classList).toContain('focus-visible:outline-lactec-primary');
    }
  });

  it('sem filtro o Todos é o apertado; o escolhido ganha anel e ícone, não só a cor', () => {
    const fixture = montar();

    expect(apertados(fixture)).toEqual(['Todos: 252 equipamentos']);
    expect(botoes(fixture).map((opcao) => opcao.getAttribute('aria-pressed'))).toEqual([
      'true',
      'false',
      'false',
      'false',
      'false',
    ]);

    fixture.componentRef.setInput('selected', 'alerta');
    fixture.detectChanges();

    const alerta = botao(fixture, 'Alerta');

    expect(apertados(fixture)).toEqual(['Alerta: 12 equipamentos']);
    expect(alerta.querySelector('mat-icon')?.textContent?.trim()).toBe('check_circle');
    expect(botao(fixture, 'Normal').querySelector('mat-icon')?.textContent?.trim())
      .toBe('radio_button_unchecked');
    for (const classe of STATUS_FILTER_SELECTED_CLASS.split(' ')) {
      expect(alerta.classList).toContain(classe);
      expect(botao(fixture, 'Normal').classList).not.toContain(classe);
    }
  });

  it('clicar escolhe a situação, clicar de novo na ativa limpa e o Todos também limpa', () => {
    const fixture = montar();
    const escolhas: (string | null)[] = [];
    fixture.componentInstance.selected.subscribe((escolha) => escolhas.push(escolha));

    botao(fixture, 'Alerta').click();
    fixture.detectChanges();

    expect(apertados(fixture)).toEqual(['Alerta: 12 equipamentos']);

    botao(fixture, 'Alerta').click();
    fixture.detectChanges();

    expect(apertados(fixture)).toEqual(['Todos: 252 equipamentos']);

    botao(fixture, 'Normal').click();
    fixture.detectChanges();
    botao(fixture, 'Todos').click();
    fixture.detectChanges();
    botao(fixture, 'Todos').click();
    fixture.detectChanges();

    expect(escolhas).toEqual(['alerta', null, 'normal', null]);
    expect(apertados(fixture)).toEqual(['Todos: 252 equipamentos']);
  });

  it('esconde a opção marcada para sumir quando vazia, e a mostra com quantidade ou escolhida', () => {
    const fixture = montar();

    expect(botao(fixture, 'Sem classificação')).toBeUndefined();

    fixture.componentRef.setInput(
      'options',
      OPCOES.map((opcao) => (opcao.value === 'sem-classificacao' ? { ...opcao, count: 3 } : opcao)),
    );
    fixture.detectChanges();

    expect(botao(fixture, 'Sem classificação').getAttribute('aria-label'))
      .toBe('Sem classificação: 3 equipamentos');

    fixture.componentRef.setInput('selected', 'sem-classificacao');
    fixture.componentRef.setInput('options', OPCOES);
    fixture.detectChanges();

    expect(apertados(fixture)).toEqual(['Sem classificação: 0 equipamentos']);

    fixture.componentRef.setInput('options', semOpcao('sem-classificacao'));
    fixture.componentRef.setInput('selected', null);
    fixture.detectChanges();

    expect(botao(fixture, 'Sem classificação')).toBeUndefined();
  });

  it('enquanto a quantidade carrega, guarda o lugar dela com um marcador do mesmo tamanho', () => {
    const fixture = montar({ options: semOpcao('alerta'), loading: true });
    const carregando = botao(fixture, 'Alerta').querySelector('[data-count]') as HTMLElement;
    const pronto = botao(fixture, 'Normal').querySelector('[data-count]') as HTMLElement;

    expect(botao(fixture, 'Alerta').getAttribute('aria-label')).toBe('Alerta: carregando quantidade');
    expect(carregando.querySelector('[data-count-placeholder]')).not.toBeNull();
    expect(carregando.textContent?.trim()).toBe('');
    expect(pronto.querySelector('[data-count-placeholder]')).toBeNull();
    expect(carregando.className).toBe(pronto.className);
    for (const classe of ['h-6', 'min-w-10', 'justify-end']) {
      expect(carregando.classList).toContain(classe);
    }
  });

  it('quantidade que não veio vira um traço e o nome diz que está indisponível', () => {
    const fixture = montar({ options: semOpcao('alerta') });
    const alerta = botao(fixture, 'Alerta');

    expect(alerta.getAttribute('aria-label')).toBe('Alerta: quantidade indisponível');
    expect(alerta.querySelector('[data-count]')?.textContent?.trim()).toBe('–');
    expect(alerta.querySelector('[data-count-placeholder]')).toBeNull();
  });

  it('o texto de apoio descreve o grupo quando é informado', () => {
    const semApoio = montar();

    expect((semApoio.nativeElement as HTMLElement).querySelector('p')).toBeNull();
    expect((semApoio.nativeElement as HTMLElement).querySelector('[role="group"]')?.hasAttribute('aria-describedby'))
      .toBeFalse();

    const fixture = montar({ hint: 'As quantidades contam só os equipamentos com laudos já lidos.' });
    const apoio = (fixture.nativeElement as HTMLElement).querySelector('p') as HTMLElement;
    const grupo = (fixture.nativeElement as HTMLElement).querySelector('[role="group"]');

    expect(apoio.textContent?.trim()).toBe('As quantidades contam só os equipamentos com laudos já lidos.');
    expect(grupo?.getAttribute('aria-describedby')).toBe(apoio.id);
  });
});
