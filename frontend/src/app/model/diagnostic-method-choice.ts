import type { DiagnosisConclusion } from './health';

export type DiagnosticMethodKey =
  | 'duval-triangles'
  | 'duval-pentagon'
  | 'ieee-c57104'
  | 'iec-60599'
  | 'nbr-7274'
  | 'rogers';

export interface DiagnosticMethodOption {
  readonly value: DiagnosticMethodKey;
  readonly label: string;
  readonly conclusions: readonly string[];
}

const SHARED_CONCLUSION_SEPARATOR = ' / ';

export const DIAGNOSTIC_METHOD_OPTIONS: readonly DiagnosticMethodOption[] = [
  {
    value: 'duval-triangles',
    label: 'Triângulos de Duval',
    conclusions: ['Triângulo 1', 'Triângulo 4', 'Triângulo 5'],
  },
  { value: 'duval-pentagon', label: 'Pentágono de Duval', conclusions: ['Pentágono de Duval'] },
  { value: 'ieee-c57104', label: 'IEEE C57.104', conclusions: ['IEEE C57.104'] },
  { value: 'iec-60599', label: 'IEC 60599', conclusions: ['NBR 7274 / IEC 60599'] },
  { value: 'nbr-7274', label: 'NBR 7274', conclusions: ['NBR 7274 / IEC 60599'] },
  { value: 'rogers', label: 'Rogers', conclusions: ['Rogers'] },
];

export const ALL_DIAGNOSTIC_METHODS: readonly DiagnosticMethodKey[] = DIAGNOSTIC_METHOD_OPTIONS.map(
  (option) => option.value,
);

export function conclusionsOfShownMethods(
  conclusions: readonly DiagnosisConclusion[],
  shown: ReadonlySet<DiagnosticMethodKey>,
): readonly DiagnosisConclusion[] {
  return conclusions.flatMap((conclusion) => {
    const owners = DIAGNOSTIC_METHOD_OPTIONS.filter((option) =>
      option.conclusions.includes(conclusion.method),
    );
    if (owners.length === 0) return [conclusion];

    const shownOwners = owners.filter((owner) => shown.has(owner.value));
    if (shownOwners.length === 0) return [];
    if (shownOwners.length === owners.length) return [conclusion];

    const method = shownOwners
      .map((owner) => owner.label)
      .sort((left, right) => conclusion.method.indexOf(left) - conclusion.method.indexOf(right))
      .join(SHARED_CONCLUSION_SEPARATOR);

    return [{ ...conclusion, method }];
  });
}
