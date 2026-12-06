import { TestBed } from '@angular/core/testing';

import { PaginationComponent } from './pagination.component';
import { PAGINATION_TOUR_TARGET, paginationTourSteps } from './pagination.tour';

function render(pageSizeOptions: { value: string; label: string }[]) {
  const fixture = TestBed.createComponent(PaginationComponent);
  fixture.componentRef.setInput('page', 1);
  fixture.componentRef.setInput('pageSize', 8);
  fixture.componentRef.setInput('total', 952);
  fixture.componentRef.setInput('pageSizeOptions', pageSizeOptions);
  fixture.detectChanges();
  return fixture.nativeElement as HTMLElement;
}

describe('PaginationComponent, alvos da ajuda guiada', () => {
  it('marca o seletor de linhas por página e a navegação entre páginas', () => {
    const screen = render([{ value: 'auto', label: 'Auto (8)' }]);

    const pageSize = screen.querySelector(`[data-tour="${PAGINATION_TOUR_TARGET.pageSize}"]`);
    const pages = screen.querySelector(`[data-tour="${PAGINATION_TOUR_TARGET.pages}"]`);
    expect(pageSize?.querySelector('select')).not.toBeNull();
    expect(pages?.textContent).toContain('1-8 de 952');
    expect(pages?.textContent).toContain('Anterior');
    expect(pages?.textContent).toContain('Próximo');
  });

  it('sem opções de tamanho não há alvo para esse passo, e o tour o pula', () => {
    const screen = render([]);

    expect(screen.querySelector(`[data-tour="${PAGINATION_TOUR_TARGET.pageSize}"]`)).toBeNull();
    expect(screen.querySelector(`[data-tour="${PAGINATION_TOUR_TARGET.pages}"]`)).not.toBeNull();
  });

  it('os passos apontam para esses alvos, e a tela sem seletor de tamanho fica só com a navegação', () => {
    expect(paginationTourSteps().map((step) => step.target)).toEqual([
      PAGINATION_TOUR_TARGET.pageSize,
      PAGINATION_TOUR_TARGET.pages,
    ]);
    expect(paginationTourSteps({ pageSize: false }).map((step) => step.target)).toEqual([
      PAGINATION_TOUR_TARGET.pages,
    ]);
  });
});

function pages(page: number, total: number) {
  const fixture = TestBed.createComponent(PaginationComponent);
  fixture.componentRef.setInput('page', page);
  fixture.componentRef.setInput('pageSize', 10);
  fixture.componentRef.setInput('total', total);
  fixture.detectChanges();
  const buttons = Array.from(
    (fixture.nativeElement as HTMLElement).querySelectorAll<HTMLButtonElement>('button[aria-label^="Página"]'),
  );
  return { fixture, buttons, numbers: buttons.map((button) => Number(button.textContent?.trim())) };
}

describe('PaginationComponent, janela de páginas', () => {
  it('na primeira página mostra ela e as quatro seguintes', () => {
    expect(pages(1, 200).numbers).toEqual([1, 2, 3, 4, 5]);
  });

  it('no meio mostra as duas anteriores e as duas posteriores', () => {
    expect(pages(7, 200).numbers).toEqual([5, 6, 7, 8, 9]);
  });

  it('perto do fim encosta na última página', () => {
    expect(pages(19, 200).numbers).toEqual([16, 17, 18, 19, 20]);
  });

  it('com poucas páginas mostra só as que existem', () => {
    expect(pages(2, 25).numbers).toEqual([1, 2, 3]);
  });

  it('marca a página atual e leva à página clicada', () => {
    const { fixture, buttons } = pages(3, 200);
    const chosen: number[] = [];
    fixture.componentInstance.pageChange.subscribe((page) => chosen.push(page));

    expect(buttons.find((button) => button.getAttribute('aria-current') === 'page')?.textContent?.trim()).toBe('3');
    buttons.find((button) => button.textContent?.trim() === '5')?.click();
    expect(chosen).toEqual([5]);
  });
});
