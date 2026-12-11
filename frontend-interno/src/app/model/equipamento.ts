export type EquipamentoTipo = 'TRANSFORMADOR' | 'DISJUNTOR' | 'REATOR' | 'COMUTADOR' | 'TANQUE';

/** Situação pelos laudos publicados, com o mesmo vocabulário do portal do cliente. */
export type EquipamentoSituacao = 'nao-conforme' | 'alerta' | 'normal' | 'sem-classificacao' | 'sem-laudo';

export interface SecaoSituacaoEquipamento {
  classification: string | null;
  reportId: string;
  publishedAt: string | null;
}

export interface SituacaoEquipamento {
  overall: EquipamentoSituacao;
  chromatography: SecaoSituacaoEquipamento | null;
  physicalChemical: SecaoSituacaoEquipamento | null;
  lastPublishedAt: string | null;
}

export interface EquipamentoRequest {
  serialNumber: string;
  tag: string;
  substation: string;
  primaryVoltage: string;
  manufacturer: string | null;
  manufactureYear: number | null;
  powerMva: string | null;
  oilType: string | null;
  oilVolumeLiters: string | null;
  companyId: string;
  type: EquipamentoTipo;
}

export interface Equipamento extends EquipamentoRequest {
  id: number;
  owner: string;
  // Calculada pelo Spring a partir dos laudos publicados para a empresa proprietária; não é editável.
  status: SituacaoEquipamento;
}

export const EQUIPAMENTO_TIPOS: { value: EquipamentoTipo; label: string }[] = [
  { value: 'TRANSFORMADOR', label: 'Transformador' },
  { value: 'DISJUNTOR', label: 'Disjuntor' },
  { value: 'REATOR', label: 'Reator' },
  { value: 'COMUTADOR', label: 'Comutador' },
  { value: 'TANQUE', label: 'Tanque' },
];

// Mesmos rótulos e mesma ordem do portal do cliente.
export const EQUIPAMENTO_SITUACOES: { value: EquipamentoSituacao; label: string }[] = [
  { value: 'nao-conforme', label: 'Não conforme' },
  { value: 'alerta', label: 'Alerta' },
  { value: 'normal', label: 'Normal' },
  { value: 'sem-laudo', label: 'Sem resultado' },
  { value: 'sem-classificacao', label: 'Sem classificação' },
];
