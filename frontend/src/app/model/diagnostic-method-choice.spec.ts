import { DIAGNOSIS_METHODS } from '@/app/services/dissolved-gas-diagnosis.service';

import {
  ALL_DIAGNOSTIC_METHODS,
  conclusionsOfShownMethods,
  DIAGNOSTIC_METHOD_OPTIONS,
  type DiagnosticMethodKey,
} from './diagnostic-method-choice';
import type { DiagnosisConclusion } from './health';

const CONCLUSOES: readonly DiagnosisConclusion[] = DIAGNOSIS_METHODS.map((method) => ({
  method,
  code: 'T2',
  description: `Veredito de ${method}`,
}));

function metodosVisiveis(...ligados: DiagnosticMethodKey[]): (string | undefined)[] {
  return conclusionsOfShownMethods(CONCLUSOES, new Set(ligados)).map((conclusao) => conclusao.method);
}

describe('Escolha dos métodos de diagnóstico exibidos', () => {
  it('toda linha que o serviço de diagnóstico publica pertence a alguma opção do seletor', () => {
    const comDono = new Set(DIAGNOSTIC_METHOD_OPTIONS.flatMap((opcao) => opcao.conclusions));

    expect(DIAGNOSIS_METHODS.filter((metodo) => !comDono.has(metodo))).toEqual([]);
    expect([...comDono].filter((metodo) => !DIAGNOSIS_METHODS.includes(metodo))).toEqual([]);
  });

  it('oferece os seis métodos, com os três triângulos numa opção só', () => {
    expect(DIAGNOSTIC_METHOD_OPTIONS.map((opcao) => opcao.label)).toEqual([
      'Triângulos de Duval',
      'Pentágono de Duval',
      'IEEE C57.104',
      'IEC 60599',
      'NBR 7274',
      'Rogers',
    ]);
  });

  it('com todos ligados a tabela fica como o serviço a publicou', () => {
    expect(conclusionsOfShownMethods(CONCLUSOES, new Set(ALL_DIAGNOSTIC_METHODS))).toEqual(CONCLUSOES);
  });

  it('desligar os triângulos tira as três linhas deles e mais nenhuma', () => {
    expect(metodosVisiveis('duval-pentagon', 'ieee-c57104', 'iec-60599', 'nbr-7274', 'rogers')).toEqual([
      'Pentágono de Duval',
      'NBR 7274 / IEC 60599',
      'Rogers',
      'IEEE C57.104',
    ]);
  });

  it('desligar a NBR 7274 tira o nome dela da linha que divide com a IEC 60599', () => {
    const linhas = conclusionsOfShownMethods(CONCLUSOES, new Set<DiagnosticMethodKey>(['iec-60599']));

    expect(linhas).toEqual([
      { method: 'IEC 60599', code: 'T2', description: 'Veredito de NBR 7274 / IEC 60599' },
    ]);
  });

  it('desligar a IEC 60599 deixa a linha só com a NBR 7274', () => {
    expect(metodosVisiveis('nbr-7274')).toEqual(['NBR 7274']);
  });

  it('a linha dividida só some quando as duas normas estão desligadas', () => {
    expect(metodosVisiveis('rogers')).toEqual(['Rogers']);
  });

  it('sem método ligado não sobra linha', () => {
    expect(metodosVisiveis()).toEqual([]);
  });

  it('linha de método que o seletor não conhece continua na tabela', () => {
    const desconhecida: DiagnosisConclusion = { method: 'Método novo', code: 'X', description: 'Y' };

    expect(conclusionsOfShownMethods([desconhecida], new Set<DiagnosticMethodKey>(['rogers']))).toEqual([
      desconhecida,
    ]);
  });
});
