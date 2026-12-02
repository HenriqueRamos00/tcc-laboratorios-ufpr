import { TestBed } from '@angular/core/testing';

import type { DuvalTriangle } from '@/app/model/health';

import { DuvalTriangleComponent } from './duval-triangle.component';

const TRIANGULO: DuvalTriangle = {
  number: 1,
  leftAxis: 'Metano CH₄ %',
  rightAxis: 'Etileno C₂H₄ %',
  baseAxis: 'Acetileno C₂H₂ %',
  zones: [],
  readings: [{ kind: 'plotada', date: '2026-07-20', point: { a: 95.2, b: 4.8, c: 0 } }],
  notApplicable: null,
};

describe('DuvalTriangleComponent', () => {
  it('mostra a data da coleta no formato dd/mm/aaaa no ponto e na dica', () => {
    const fixture = TestBed.createComponent(DuvalTriangleComponent);
    fixture.componentRef.setInput('triangle', TRIANGULO);
    fixture.detectChanges();

    const ponto: SVGCircleElement = fixture.nativeElement.querySelector('circle[tabindex="0"]');
    expect(ponto.getAttribute('aria-label')).toMatch(/^20\/07\/2026, /);

    ponto.dispatchEvent(new Event('mouseenter'));
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('20/07/2026 - CH₄ 95,2%');
    expect(fixture.nativeElement.textContent).not.toContain('2026-07-20');
  });
});
