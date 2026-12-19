import { TestBed } from '@angular/core/testing';
import { FormControl, FormGroup } from '@angular/forms';

import type { CertificateNumberInputComponent } from './certificate-number-input.component';

describe('CertificateNumberInputComponent', () => {
  let NumberInput: typeof CertificateNumberInputComponent;
  class ModalControllerStub {}

  beforeAll(async () => {
    vi.doMock('@ionic/angular/standalone', () => ({
      IonButton: class {},
      IonCard: class {},
      IonCardContent: class {},
      IonIcon: class {},
      IonInput: class {},
      IonNote: class {},
      IonSpinner: class {},
      ModalController: ModalControllerStub,
    }));
    ({ CertificateNumberInputComponent: NumberInput } =
      await import('./certificate-number-input.component'));
  });

  afterAll(() => vi.doUnmock('@ionic/angular/standalone'));

  function setup() {
    const batch = new FormControl('', { nonNullable: true });
    const number = new FormControl('', { nonNullable: true });
    const form = new FormGroup({ batch, number });

    TestBed.configureTestingModule({
      imports: [NumberInput],
      providers: [ModalControllerStub],
    }).overrideComponent(NumberInput, { set: { template: '', imports: [] } });
    const fixture = TestBed.createComponent(NumberInput);
    fixture.componentRef.setInput('batchControl', batch);
    fixture.componentRef.setInput('numberControl', number);
    fixture.detectChanges();
    return { component: fixture.componentInstance, form };
  }

  it('removes leading zeros before the group sees the edited value', () => {
    const { form } = setup();
    const changes = vi.fn();
    form.valueChanges.subscribe(changes);

    form.controls.batch.setValue('02');
    form.controls.number.setValue('004693');

    expect(changes.mock.calls).toEqual([
      [{ batch: '2', number: '' }],
      [{ batch: '2', number: '4693' }],
    ]);
  });

  it('handles the full clipboard text before the input can truncate it', () => {
    const { component, form } = setup();
    const pasteNumber = (
      component as unknown as {
        pasteNumber: (event: ClipboardEvent, control: FormControl<string>, maxLength: number) => void;
      }
    ).pasteNumber.bind(component);
    const input = document.createElement('input');

    function paste(text: string, control: FormControl<string>, length: number): void {
      const preventDefault = vi.fn();
      pasteNumber(
        {
          target: input,
          clipboardData: { getData: () => text },
          preventDefault,
        } as unknown as ClipboardEvent,
        control,
        length,
      );
      expect(preventDefault).toHaveBeenCalled();
    }

    paste(' 12', form.controls.batch, 2);
    paste(' 123456', form.controls.number, 6);
    expect(form.getRawValue()).toEqual({ batch: '12', number: '123456' });

    paste('1234567', form.controls.number, 6);
    expect(form.controls.number.value).toBe('123456');
  });
});
