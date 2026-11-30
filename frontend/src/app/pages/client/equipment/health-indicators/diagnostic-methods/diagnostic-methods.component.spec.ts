import { OverlayContainer } from '@angular/cdk/overlay';
import { type ComponentFixture, TestBed } from '@angular/core/testing';

import type { DiagnosisOutcome } from '@/app/model/health';
import type { OilType } from '@/app/model/insulating-oil';
import {
  chromatographySamplesOfEquipment,
  dissolvedGasBlockOf,
} from '@/app/model/measured-gas-sample.spec-util';
import { DissolvedGasDiagnosisService } from '@/app/services/dissolved-gas-diagnosis.service';

import { DiagnosticMethodsComponent } from './diagnostic-methods.component';

const MINERAL: OilType = { kind: 'mineral', reported: 'Óleo Mineral Isolante' };
const ESTER: OilType = { kind: 'natural-ester', reported: 'Éster Natural' };

type Tela = ComponentFixture<DiagnosticMethodsComponent>;

describe('DiagnosticMethodsComponent, a escolha dos métodos exibidos', () => {
  let camada: HTMLElement;

  beforeEach(() => {
    camada = TestBed.inject(OverlayContainer).getContainerElement();
  });

  afterEach(() => {
    TestBed.inject(OverlayContainer).ngOnDestroy();
  });

  function diagnostico(oleo: OilType): DiagnosisOutcome | null {
    return TestBed.inject(DissolvedGasDiagnosisService).diagnose(
      dissolvedGasBlockOf(chromatographySamplesOfEquipment('571289')),
      oleo,
    );
  }

  function montar(oleo: OilType = MINERAL): Tela {
    const fixture = TestBed.createComponent(DiagnosticMethodsComponent);
    fixture.componentRef.setInput('diagnosis', diagnostico(oleo));
    fixture.detectChanges();
    return fixture;
  }

  function raiz(fixture: Tela): HTMLElement {
    return fixture.nativeElement as HTMLElement;
  }

  function alternar(fixture: Tela, ...rotulos: string[]): void {
    raiz(fixture).querySelector<HTMLButtonElement>('app-multi-select button')!.click();
    fixture.detectChanges();
    for (const rotulo of rotulos) {
      const opcao = Array.from(camada.querySelectorAll('label')).find(
        (candidata) => candidata.textContent?.trim() === rotulo,
      );
      opcao!.querySelector('input')!.click();
      fixture.detectChanges();
    }
    camada.querySelector<HTMLElement>('.cdk-overlay-backdrop')!.click();
    fixture.detectChanges();
  }

  function figuras(fixture: Tela): Record<string, number> {
    const tela = raiz(fixture);
    return {
      triangulos: tela.querySelectorAll('app-duval-triangle').length,
      pentagono: tela.querySelectorAll('app-duval-pentagon').length,
      ieee: tela.querySelectorAll('app-ieee-c57104-chart').length,
      razoes: tela.querySelectorAll('app-gas-ratio-table').length,
      codigosIec: tela.querySelectorAll('app-iec-60599-fault-codes').length,
      nbr: tela.querySelectorAll('app-nbr-7274-chart').length,
    };
  }

  function linhas(fixture: Tela): (string | undefined)[] {
    return Array.from(raiz(fixture).querySelectorAll('ul li')).map((linha) =>
      linha.textContent?.split('>')[0].trim(),
    ).filter((metodo) => LINHAS_DA_TABELA.has(metodo ?? ''));
  }

  const LINHAS_DA_TABELA = new Set([
    'Triângulo 1',
    'Triângulo 4',
    'Triângulo 5',
    'Pentágono de Duval',
    'NBR 7274 / IEC 60599',
    'NBR 7274',
    'IEC 60599',
    'Rogers',
    'IEEE C57.104',
  ]);

  it('por padrão todos os métodos estão ligados: todas as figuras e as sete linhas', () => {
    const fixture = montar();

    expect(raiz(fixture).querySelector('app-multi-select button')?.textContent).toContain('Todos');
    expect(figuras(fixture)).toEqual({
      triangulos: 3,
      pentagono: 1,
      ieee: 1,
      razoes: 2,
      codigosIec: 1,
      nbr: 1,
    });
    expect(linhas(fixture)).toEqual([
      'Triângulo 1',
      'Triângulo 4',
      'Triângulo 5',
      'Pentágono de Duval',
      'NBR 7274 / IEC 60599',
      'Rogers',
      'IEEE C57.104',
    ]);
    expect(raiz(fixture).querySelector('app-info-notice')).toBeNull();
  });

  it('desligar a NBR 7274 esconde o gráfico dela e tira o nome dela da tabela', () => {
    const fixture = montar();

    alternar(fixture, 'NBR 7274');

    expect(figuras(fixture)).toEqual({
      triangulos: 3,
      pentagono: 1,
      ieee: 1,
      razoes: 2,
      codigosIec: 1,
      nbr: 0,
    });
    expect(linhas(fixture)).toEqual([
      'Triângulo 1',
      'Triângulo 4',
      'Triângulo 5',
      'Pentágono de Duval',
      'IEC 60599',
      'Rogers',
      'IEEE C57.104',
    ]);
    expect(raiz(fixture).textContent).not.toContain('NBR 7274 / IEC 60599');
    expect(raiz(fixture).querySelector('app-multi-select button')?.textContent).toContain('5 de 6');
  });

  it('desligar os triângulos esconde os três de uma vez, com as três linhas', () => {
    const fixture = montar();

    alternar(fixture, 'Triângulos de Duval');

    expect(figuras(fixture)['triangulos']).toBe(0);
    expect(linhas(fixture)).toEqual([
      'Pentágono de Duval',
      'NBR 7274 / IEC 60599',
      'Rogers',
      'IEEE C57.104',
    ]);
  });

  it('desligar a IEC 60599 esconde a tabela de razões e a legenda de códigos, e Rogers continua', () => {
    const fixture = montar();

    alternar(fixture, 'IEC 60599');

    expect(figuras(fixture)['razoes']).toBe(1);
    expect(figuras(fixture)['codigosIec']).toBe(0);
    expect(raiz(fixture).querySelector('app-gas-ratio-table')?.textContent).toContain('ROGERS');
    expect(linhas(fixture)).toContain('NBR 7274');
    expect(linhas(fixture)).not.toContain('NBR 7274 / IEC 60599');
  });

  it('religar o método traz a figura e a linha de volta', () => {
    const fixture = montar();

    alternar(fixture, 'Rogers');
    expect(figuras(fixture)['razoes']).toBe(1);
    expect(linhas(fixture)).not.toContain('Rogers');

    alternar(fixture, 'Rogers');
    expect(figuras(fixture)['razoes']).toBe(2);
    expect(linhas(fixture)).toContain('Rogers');
  });

  it('com todos desligados mostra o aviso informativo no lugar das figuras e da tabela', () => {
    const fixture = montar();

    alternar(
      fixture,
      'Triângulos de Duval',
      'Pentágono de Duval',
      'IEEE C57.104',
      'IEC 60599',
      'NBR 7274',
      'Rogers',
    );
    const aviso = raiz(fixture).querySelector('app-info-notice [role="status"]') as HTMLElement;

    expect(aviso.textContent).toContain('Nenhum método de diagnóstico selecionado');
    expect(aviso.textContent).toContain('Selecione ao menos um método de diagnóstico');
    expect(aviso.classList).toContain('bg-lactec-info-surface');
    expect(aviso.classList).toContain('border-lactec-info-line');
    expect(Object.values(figuras(fixture)).every((quantidade) => quantidade === 0)).toBeTrue();
    expect(raiz(fixture).querySelector('h3')).toBeNull();
    expect(raiz(fixture).querySelector('app-multi-select button')?.textContent).toContain('Nenhum');
  });

  it('a escolha vale enquanto a sessão durar: voltar à aba encontra os mesmos métodos', () => {
    const primeira = montar();
    alternar(primeira, 'NBR 7274', 'Rogers');
    primeira.destroy();

    const segunda = montar();

    expect(figuras(segunda)['nbr']).toBe(0);
    expect(figuras(segunda)['razoes']).toBe(1);
    expect(raiz(segunda).querySelector('app-multi-select button')?.textContent).toContain('4 de 6');
  });

  it('diagnóstico não aplicado continua como era, sem seletor e sem aviso', () => {
    const fixture = montar(ESTER);

    expect(raiz(fixture).querySelector('app-multi-select')).toBeNull();
    expect(raiz(fixture).querySelector('app-info-notice')).toBeNull();
    expect(raiz(fixture).textContent).toContain('Método não aplicável a este tipo de óleo');
    expect(raiz(fixture).querySelectorAll('ul li').length).toBe(7);
  });

  it('diagnóstico não aplicado ignora a escolha feita em outro equipamento', () => {
    const aplicado = montar();
    alternar(aplicado, 'NBR 7274');
    aplicado.destroy();

    const fixture = montar(ESTER);
    const metodos = Array.from(raiz(fixture).querySelectorAll('ul li')).map((linha) =>
      linha.textContent?.split('>')[0].trim(),
    );

    expect(metodos).toContain('NBR 7274 / IEC 60599');
    expect(metodos.length).toBe(7);
  });
});
