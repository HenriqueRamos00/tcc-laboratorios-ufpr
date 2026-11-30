import { OverlayContainer } from '@angular/cdk/overlay';
import { type ComponentFixture, TestBed } from '@angular/core/testing';

import { MultiSelectComponent, type MultiSelectOption } from './multi-select.component';

const OPCOES: readonly MultiSelectOption[] = [
  { value: 'a', label: 'Método A' },
  { value: 'b', label: 'Método B' },
  { value: 'c', label: 'Método C' },
];

type Tela = ComponentFixture<MultiSelectComponent>;

describe('MultiSelectComponent', () => {
  let camada: HTMLElement;

  beforeEach(() => {
    camada = TestBed.inject(OverlayContainer).getContainerElement();
  });

  afterEach(() => {
    TestBed.inject(OverlayContainer).ngOnDestroy();
  });

  function montar(selecionados: readonly string[] = ['a', 'b', 'c']): Tela {
    const fixture = TestBed.createComponent(MultiSelectComponent);
    fixture.componentRef.setInput('label', 'Métodos exibidos');
    fixture.componentRef.setInput('options', OPCOES);
    fixture.componentRef.setInput('selected', selecionados);
    fixture.detectChanges();
    return fixture;
  }

  function gatilho(fixture: Tela): HTMLButtonElement {
    return (fixture.nativeElement as HTMLElement).querySelector('button') as HTMLButtonElement;
  }

  function abrir(fixture: Tela): void {
    gatilho(fixture).click();
    fixture.detectChanges();
  }

  function caixas(): HTMLInputElement[] {
    return Array.from(camada.querySelectorAll<HTMLInputElement>('input[type="checkbox"]'));
  }

  function resumo(fixture: Tela): string | undefined {
    return gatilho(fixture).querySelector('span')?.textContent?.trim();
  }

  it('o botão é nomeado pelo rótulo e pelo resumo, e começa fechado', () => {
    const fixture = montar();
    const botao = gatilho(fixture);
    const nome = (botao.getAttribute('aria-labelledby') ?? '')
      .split(' ')
      .map((id) => (fixture.nativeElement as HTMLElement).querySelector(`#${id}`)?.textContent?.trim());

    expect(botao.type).toBe('button');
    expect(nome).toEqual(['Métodos exibidos', 'Todos']);
    expect(botao.getAttribute('aria-haspopup')).toBe('dialog');
    expect(botao.getAttribute('aria-expanded')).toBe('false');
    expect(botao.hasAttribute('aria-controls')).toBeFalse();
    expect(caixas()).toEqual([]);
  });

  it('aberto, mostra uma caixa de seleção rotulada por opção, marcada conforme a escolha', () => {
    const fixture = montar(['a', 'c']);

    abrir(fixture);
    const painel = camada.querySelector('[role="dialog"]') as HTMLElement;
    const rotulos = Array.from(painel.querySelectorAll('label')).map((rotulo) => rotulo.textContent?.trim());

    expect(gatilho(fixture).getAttribute('aria-expanded')).toBe('true');
    expect(gatilho(fixture).getAttribute('aria-controls')).toBe(painel.id);
    expect(
      (fixture.nativeElement as HTMLElement)
        .querySelector(`#${painel.getAttribute('aria-labelledby')}`)
        ?.textContent?.trim(),
    ).toBe('Métodos exibidos');
    expect(rotulos).toEqual(['Método A', 'Método B', 'Método C']);
    expect(caixas().map((caixa) => caixa.checked)).toEqual([true, false, true]);
    expect(painel.querySelectorAll('label input').length).toBe(3);
  });

  it('marcar e desmarcar emite a escolha na ordem das opções e mantém o painel aberto', () => {
    const fixture = montar(['c']);
    const escolhas: (readonly string[])[] = [];
    fixture.componentInstance.selected.subscribe((escolha) => escolhas.push(escolha));

    abrir(fixture);
    caixas()[0].click();
    fixture.detectChanges();
    caixas()[2].click();
    fixture.detectChanges();

    expect(escolhas).toEqual([['a', 'c'], ['a']]);
    expect(caixas().map((caixa) => caixa.checked)).toEqual([true, false, false]);
  });

  it('o resumo diz todos, nenhum, o nome do único escolhido ou quantos de quantos', () => {
    const fixture = montar();
    expect(resumo(fixture)).toBe('Todos');

    fixture.componentRef.setInput('selected', ['a', 'b']);
    fixture.detectChanges();
    expect(resumo(fixture)).toBe('2 de 3');

    fixture.componentRef.setInput('selected', ['b']);
    fixture.detectChanges();
    expect(resumo(fixture)).toBe('Método B');

    fixture.componentRef.setInput('selected', []);
    fixture.detectChanges();
    expect(resumo(fixture)).toBe('Nenhum');
  });

  it('abre com o foco na primeira caixa, e Esc fecha devolvendo o foco ao botão', async () => {
    const fixture = montar();
    document.body.appendChild(fixture.nativeElement);
    gatilho(fixture).focus();

    abrir(fixture);
    await fixture.whenStable();

    expect(document.activeElement).toBe(caixas()[0]);

    caixas()[0].dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', keyCode: 27, bubbles: true }));
    fixture.detectChanges();
    await fixture.whenStable();

    expect(caixas()).toEqual([]);
    expect(gatilho(fixture).getAttribute('aria-expanded')).toBe('false');
    expect(document.activeElement).toBe(gatilho(fixture));

    (fixture.nativeElement as HTMLElement).remove();
  });

  it('clicar fora fecha o painel', () => {
    const fixture = montar();

    abrir(fixture);
    (camada.querySelector('.cdk-overlay-backdrop') as HTMLElement).click();
    fixture.detectChanges();

    expect(caixas()).toEqual([]);
    expect(gatilho(fixture).getAttribute('aria-expanded')).toBe('false');
  });
});
