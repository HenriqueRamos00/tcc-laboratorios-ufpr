import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { of, Subject, throwError } from 'rxjs';

import { Equipamento, EquipamentoRequest } from '@/app/model/equipamento';
import { EmpresaEquipamento, EquipamentosService } from '@/app/services/equipamentos.service';
import { EquipamentoFormDialogComponent } from './equipamento-form-dialog.component';

describe('Formulário de equipamento', () => {
  const fields = {
    serialNumber: '00099001', tag: 'TR-C10', type: 'TRANSFORMADOR', substation: 'SE Norte',
    primaryVoltage: '13.8', manufacturer: 'WEG', manufactureYear: 2018, powerMva: '25.5',
    oilType: 'Mineral', oilVolumeLiters: '1200', companyId: '3',
  } satisfies EquipamentoRequest;
  const empresa: EmpresaEquipamento = { id: '3', legalName: 'UFPR', cnpj: '04368898000106', status: 'ACTIVE' };
  const equipamento: Equipamento = {
    id: 12, ...fields, owner: 'UFPR',
    status: {
      overall: 'nao-conforme',
      chromatography: { classification: 'nao-conforme', reportId: '41', publishedAt: '2026-09-21T13:00:00Z' },
      physicalChemical: { classification: 'normal', reportId: '42', publishedAt: '2026-09-22T18:00:00Z' },
      lastPublishedAt: '2026-09-22T18:00:00Z',
    },
  };
  let service: jasmine.SpyObj<EquipamentosService>;
  let dialogRef: jasmine.SpyObj<MatDialogRef<EquipamentoFormDialogComponent>>;

  beforeEach(() => {
    service = jasmine.createSpyObj<EquipamentosService>('EquipamentosService', ['create', 'update', 'listCompanies']);
    service.listCompanies.and.returnValue(of([empresa]));
    dialogRef = jasmine.createSpyObj<MatDialogRef<EquipamentoFormDialogComponent>>('MatDialogRef', ['close']);
  });

  function createComponent(equipamento: Equipamento | null = null) {
    TestBed.configureTestingModule({
      imports: [EquipamentoFormDialogComponent],
      providers: [
        { provide: MAT_DIALOG_DATA, useValue: { equipamento } },
        { provide: MatDialogRef, useValue: dialogRef },
        { provide: EquipamentosService, useValue: service },
      ],
    });
    const fixture = TestBed.createComponent(EquipamentoFormDialogComponent);
    fixture.detectChanges();
    return fixture;
  }

  it('começa vazio e exige todos os seis campos', () => {
    const fixture = createComponent();
    const component = fixture.componentInstance;
    const initialValues = component.form.getRawValue();
    expect(Object.entries(initialValues).filter(([field]) => field !== 'manufactureYear')
      .every(([, value]) => value === '')).toBeTrue();
    expect(initialValues.manufactureYear).toBeNull();
    component.save();
    expect(component.form.invalid).toBeTrue();
    const requiredFields = ['serialNumber', 'tag', 'type', 'substation', 'primaryVoltage', 'companyId'] as const;
    expect(requiredFields.every((field) => component.form.controls[field].invalid
      && component.form.controls[field].touched)).toBeTrue();
    expect(['manufacturer', 'manufactureYear', 'powerMva', 'oilType', 'oilVolumeLiters']
      .every((field) => component.form.get(field)?.valid)).toBeTrue();
    expect(service.create).not.toHaveBeenCalled();
  });

  it('preenche a edição sem modificar a linha ao cancelar', () => {
    const component = createComponent(equipamento).componentInstance;
    expect(component.form.getRawValue()).toEqual(fields);
    component.form.controls.tag.setValue('TR-B08');
    component.close();
    expect(equipamento.tag).toBe('TR-C10');
    expect(service.update).not.toHaveBeenCalled();
    expect(service.create).not.toHaveBeenCalled();
    expect(dialogRef.close).toHaveBeenCalledWith();
  });

  for (const [field, limit] of [['serialNumber', 100], ['tag', 100], ['substation', 150]] as const) {
    it(`valida ${field} após remover espaços e aplica seu limite`, () => {
      const component = createComponent().componentInstance;
      const control = component.form.controls[field];
      control.setValue('   ');
      expect(control.invalid).toBeTrue();
      control.setValue(' ' + 'a'.repeat(limit) + ' ');
      expect(control.valid).toBeTrue();
      control.setValue('a'.repeat(limit + 1));
      expect(control.invalid).toBeTrue();
    });
  }

  it('valida tensão positiva e precisão com ponto ou vírgula', () => {
    const control = createComponent().componentInstance.form.controls.primaryVoltage;
    for (const value of ['', ' ', '0', '0.000', '-1', '1000000', '1.0001', '1e3', 'NaN', '1,2,3', 'abc']) {
      control.setValue(value);
      expect(control.invalid).withContext(value).toBeTrue();
    }
    for (const value of ['0.001', '13,8', '999999.999', ' 138.250 ']) {
      control.setValue(value);
      expect(control.valid).withContext(value).toBeTrue();
    }
  });

  it('normaliza textos e vírgula, preserva zeros e fecha com o equipamento criado', () => {
    const saved = equipamento;
    service.create.and.returnValue(of(saved));
    const component = createComponent().componentInstance;
    component.form.setValue({ ...fields, serialNumber: ' 00099001 ', tag: ' TR-C10 ', substation: ' SE Norte ', primaryVoltage: ' 13,8 ', powerMva: '25,5', oilVolumeLiters: '1200,00' });
    component.save();
    expect(service.create).toHaveBeenCalledOnceWith({ ...fields, powerMva: '25.5', oilVolumeLiters: '1200.00' });
    expect(dialogRef.close).toHaveBeenCalledOnceWith(saved);
  });

  it('envia todos os campos editáveis na atualização', () => {
    const updated = { ...equipamento, tag: 'TR-B08' };
    service.update.and.returnValue(of(updated));
    const component = createComponent(equipamento).componentInstance;
    component.form.patchValue({ tag: 'TR-B08' });
    component.save();
    expect(service.update).toHaveBeenCalledOnceWith(12, { ...fields, tag: 'TR-B08' });
    expect(service.create).not.toHaveBeenCalled();
    expect(dialogRef.close).toHaveBeenCalledOnceWith(updated);
  });

  it('mostra a situação pelos laudos só na edição, sem campo para alterá-la', () => {
    const edicao: HTMLElement = createComponent(equipamento).nativeElement;
    const situacao = edicao.querySelector('[data-testid="equipamento-situacao"]');
    expect(situacao?.querySelector('app-situacao-equipamento')?.textContent?.trim()).toBe('Não conforme');
    expect(situacao?.textContent).toContain('laudos publicados');
    expect(situacao?.querySelector('select, input')).toBeNull();
    expect(edicao.querySelector('#equipamento-risk')).toBeNull();

    TestBed.resetTestingModule();
    const cadastro: HTMLElement = createComponent().nativeElement;
    expect(cadastro.querySelector('[data-testid="equipamento-situacao"]')).toBeNull();
  });

  it('permite cadastrar sem dados de placa adicionais e envia ausências como null', () => {
    service.create.and.returnValue(of(equipamento));
    const component = createComponent().componentInstance;
    component.form.patchValue(fields);
    component.form.patchValue({ manufacturer: ' ', manufactureYear: null, powerMva: '', oilType: '', oilVolumeLiters: ' ' });
    component.save();
    expect(service.create).toHaveBeenCalledOnceWith({
      ...fields, manufacturer: null, manufactureYear: null, powerMva: null, oilType: null, oilVolumeLiters: null,
    });
  });

  it('recusa potência não positiva, volume negativo e ano inválido sem perder os valores informados', () => {
    const component = createComponent().componentInstance;
    component.form.patchValue(fields);
    for (const value of ['0', '-1', '1.0001', '1e3']) {
      component.form.controls.powerMva.setValue(value);
      expect(component.form.controls.powerMva.invalid).withContext(value).toBeTrue();
    }
    component.form.controls.powerMva.setValue('25,5');
    expect(component.form.controls.powerMva.valid).toBeTrue();
    component.form.controls.oilVolumeLiters.setValue('-1');
    expect(component.form.controls.oilVolumeLiters.invalid).toBeTrue();
    component.form.controls.oilVolumeLiters.setValue('0');
    expect(component.form.controls.oilVolumeLiters.valid).toBeTrue();
    for (const value of [0, -1, 2018.5, 10000]) {
      component.form.controls.manufactureYear.setValue(value);
      expect(component.form.controls.manufactureYear.invalid).withContext(String(value)).toBeTrue();
    }
    component.save();
    expect(service.create).not.toHaveBeenCalled();
    expect(component.form.controls.manufactureYear.value).toBe(10000);
  });

  for (const editing of [false, true]) {
    it(`preserva a entrada e permite tentar novamente após falha de ${editing ? 'edição' : 'criação'}`, () => {
      const failure = throwError(() => new HttpErrorResponse({ status: 400, error: { message: 'Tensão inválida' } }));
      service.create.and.returnValue(failure);
      service.update.and.returnValue(failure);
      const component = createComponent(editing ? equipamento : null).componentInstance;
      const entered = { ...fields, primaryVoltage: '13,8' };
      component.form.setValue(entered);
      component.save();
      expect(component.form.getRawValue()).toEqual(entered);
      expect(component.serverError()).toBe('Tensão inválida');
      expect(component.saving()).toBeFalse();
      expect(dialogRef.disableClose).toBeFalse();
      expect(dialogRef.close).not.toHaveBeenCalled();
      component.save();
      expect(editing ? service.update : service.create).toHaveBeenCalledTimes(2);
    });
  }

  it('bloqueia envio duplicado, cancelamento e fechamento durante a gravação', () => {
    const pending = new Subject<Equipamento>();
    service.create.and.returnValue(pending);
    const fixture = createComponent();
    const component = fixture.componentInstance;
    component.form.setValue(fields);
    component.save();
    component.save();
    component.close();
    fixture.detectChanges();
    expect(service.create).toHaveBeenCalledTimes(1);
    expect(component.saving()).toBeTrue();
    expect(dialogRef.disableClose).toBeTrue();
    expect(dialogRef.close).not.toHaveBeenCalled();
    for (const button of Array.from(fixture.nativeElement.querySelectorAll('button')) as HTMLButtonElement[]) {
      expect(button.disabled).toBeTrue();
    }
    expect((fixture.nativeElement.querySelector('fieldset') as HTMLFieldSetElement).disabled).toBeTrue();
    pending.next(equipamento);
    pending.complete();
    expect(dialogRef.close).toHaveBeenCalledOnceWith(equipamento);
  });

  it('mantém metadados adicionais opcionais nulos e valida seus limites', () => {
    const component = createComponent().componentInstance;
    component.form.patchValue(fields);
    component.form.patchValue({
      manufacturer: ' ', manufactureYear: null, powerMva: '', oilType: ' ', oilVolumeLiters: '',
    });
    expect(component.form.valid).toBeTrue();
    component.form.patchValue({
      manufactureYear: 0, powerMva: '0', oilVolumeLiters: '-1',
    });
    expect(component.form.controls.manufactureYear.invalid).toBeTrue();
    expect(component.form.controls.powerMva.invalid).toBeTrue();
    expect(component.form.controls.oilVolumeLiters.invalid).toBeTrue();
    component.form.patchValue({ manufactureYear: 2020, powerMva: '25,250', oilVolumeLiters: '0' });
    expect(component.form.controls.manufactureYear.valid).toBeTrue();
    expect(component.form.controls.powerMva.valid).toBeTrue();
    expect(component.form.controls.oilVolumeLiters.valid).toBeTrue();
    component.form.setValue({
      ...fields, manufacturer: ' ', manufactureYear: null, powerMva: '', oilType: ' ', oilVolumeLiters: '',
    });
    service.create.and.returnValue(of({ ...equipamento, manufacturer: null, manufactureYear: null,
      powerMva: null, oilType: null, oilVolumeLiters: null }));
    component.save();
    expect(service.create).toHaveBeenCalledOnceWith({
      ...fields, manufacturer: null, manufactureYear: null, powerMva: null, oilType: null, oilVolumeLiters: null,
    });
  });

  it('mostra razão social e CNPJ e envia somente o identificador da empresa escolhida', () => {
    const outra = { ...empresa, id: '4', cnpj: '11222333000181' };
    service.listCompanies.and.returnValue(of([empresa, outra]));
    service.create.and.returnValue(of({ ...equipamento, companyId: '4' }));
    const fixture = createComponent();
    const component = fixture.componentInstance;
    const select = fixture.nativeElement.querySelector('#equipamento-owner') as HTMLSelectElement;
    expect(select.options[1].textContent).toContain(empresa.cnpj);
    expect(select.options[2].textContent).toContain(outra.cnpj);
    component.form.setValue({ ...fields, companyId: '4' });
    component.save();
    expect(service.create).toHaveBeenCalledOnceWith({ ...fields, companyId: '4' });
  });

  it('oferece empresas ativas e preserva apenas a empresa inativa já vinculada', () => {
    const inativa = { ...empresa, status: 'INACTIVE' as const };
    const outraInativa = { ...inativa, id: '5' };
    const ativa = { ...empresa, id: '4' };
    service.listCompanies.and.returnValue(of([inativa, outraInativa, ativa]));
    const fixture = createComponent(equipamento);
    const component = fixture.componentInstance;
    expect(component.companyOptions()).toEqual([inativa, ativa]);
    expect(component.form.controls.companyId.valid).toBeTrue();
    expect(fixture.nativeElement.textContent).toContain('(inativa)');
    component.form.controls.companyId.setValue('5');
    component.save();
    expect(component.form.invalid).toBeTrue();
    expect(service.update).not.toHaveBeenCalled();
  });

  it('informa ausência de empresas e impede salvar sem um proprietário cadastrado', () => {
    service.listCompanies.and.returnValue(of([{ ...empresa, status: 'INACTIVE' as const }]));
    const fixture = createComponent();
    const component = fixture.componentInstance;
    expect(component.companyOptions()).toEqual([]);
    expect(fixture.nativeElement.textContent).toContain('Nenhuma empresa ativa disponível');
    component.form.setValue(fields);
    component.save();
    expect(service.create).not.toHaveBeenCalled();
    expect(fixture.nativeElement.querySelector('button[type="submit"]').disabled).toBeTrue();
  });

  it('bloqueia gravação durante o carregamento e permite repetir a consulta após falha', () => {
    const pending = new Subject<EmpresaEquipamento[]>();
    service.listCompanies.and.returnValue(pending);
    const fixture = createComponent();
    const component = fixture.componentInstance;
    component.form.setValue(fields);
    component.save();
    expect(component.loadingCompanies()).toBeTrue();
    expect(service.create).not.toHaveBeenCalled();
    expect(fixture.nativeElement.textContent).toContain('Carregando empresas');
    pending.error(new HttpErrorResponse({ status: 500 }));
    fixture.detectChanges();
    expect(component.companiesError()).toBeTrue();
    expect(component.loadingCompanies()).toBeFalse();
    component.save();
    expect(service.create).not.toHaveBeenCalled();
    service.listCompanies.and.returnValue(of([empresa]));
    const retry = Array.from(fixture.nativeElement.querySelectorAll('button'))
      .find((button) => (button as HTMLButtonElement).textContent?.includes('Tentar novamente')) as HTMLButtonElement;
    retry.click();
    fixture.detectChanges();
    expect(component.companiesError()).toBeFalse();
    expect(component.form.getRawValue()).toEqual(fields);
    expect(component.form.valid).toBeTrue();
  });
});
