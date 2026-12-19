import { Component, computed, effect, inject, input, output, signal } from '@angular/core';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import {
  IonButton,
  IonCard,
  IonCardContent,
  IonIcon,
  IonInput,
  IonNote,
  IonSpinner,
  ModalController,
} from '@ionic/angular/standalone';
import { addIcons } from 'ionicons';
import { barcodeOutline } from 'ionicons/icons';

@Component({
  selector: 'app-certificate-number-input',
  imports: [
    IonButton,
    IonCard,
    IonCardContent,
    IonIcon,
    IonInput,
    IonNote,
    IonSpinner,
    ReactiveFormsModule,
  ],
  templateUrl: './certificate-number-input.component.html',
  styleUrl: './certificate-number-input.component.scss',
})
export class CertificateNumberInputComponent {
  readonly batchControl = input.required<FormControl<string>>();
  readonly numberControl = input.required<FormControl<string>>();
  readonly helperText = input('Введіть або проскануйте код сертифіката.');
  readonly helperColor = input('medium');
  readonly errorText = input('');
  readonly pending = input(false);
  readonly submitDisabled = input(false);
  readonly scannerDisabled = input(false);
  readonly submitLabel = input<string | null>(null);
  readonly submitted = output<void>();

  protected readonly helperVisible = computed(
    () => this.pending() || this.helperText().length > 0,
  );
  protected readonly errorVisible = computed(
    () => this.numberInvalid() && this.errorText().length > 0,
  );

  private readonly modalController = inject(ModalController);
  private readonly controlRevision = signal(0);
  private readonly numberInvalid = computed(() => {
    this.controlRevision();
    return this.numberControl().touched && this.numberControl().invalid;
  });

  constructor() {
    addIcons({ barcodeOutline });
    effect((onCleanup) => {
      const batch = this.batchControl();
      const number = this.numberControl();
      const batchChanges = batch.valueChanges.subscribe(() => this.removeLeadingZeros(batch));
      const numberChanges = number.valueChanges.subscribe(() => this.removeLeadingZeros(number));
      const numberEvents = number.events.subscribe(() =>
        this.controlRevision.update((value) => value + 1),
      );
      onCleanup(() => {
        batchChanges.unsubscribe();
        numberChanges.unsubscribe();
        numberEvents.unsubscribe();
      });
    });
  }

  protected pasteNumber(event: ClipboardEvent, control: FormControl<string>, maxLength: number): void {
    const input = event.target;
    if (!(input instanceof HTMLInputElement)) {
      return;
    }

    event.preventDefault();
    const pasted = event.clipboardData?.getData('text').trim();
    if (!pasted || !/^\d+$/.test(pasted)) {
      return;
    }

    const start = input.selectionStart ?? input.value.length;
    const end = input.selectionEnd ?? start;
    const value = input.value.slice(0, start) + pasted + input.value.slice(end);
    if (value.length <= maxLength) {
      control.markAsDirty();
      control.setValue(value);
    }
  }

  private removeLeadingZeros(control: FormControl<string>): void {
    const value = control.value.replace(/^0+(?=[0-9])/, '');
    if (value !== control.value) {
      // The original change will update the form group with this value.
      control.setValue(value, { onlySelf: true, emitEvent: false });
    }
  }

  protected async openCertificateScanner(): Promise<void> {
    const { CertificateQrScannerComponent } =
      await import('./certificate-qr-scanner.component');
    const modal = await this.modalController.create({
      component: CertificateQrScannerComponent,
    });

    await modal.present();
    const result = await modal.onDidDismiss<{ batch?: string; number?: string }>();
    if (result.data?.batch === undefined || result.data.number === undefined) {
      return;
    }

    this.batchControl().setValue(result.data.batch);
    this.numberControl().setValue(result.data.number);
    this.batchControl().markAsDirty();
    this.numberControl().markAsDirty();
    this.batchControl().markAsTouched();
    this.numberControl().markAsTouched();
  }

  protected submit(): void {
    if (!this.submitDisabled()) {
      this.submitted.emit();
    }
  }

  protected onEnter(event: Event): void {
    if (this.submitLabel() === null || this.submitDisabled()) {
      return;
    }
    event.preventDefault();
    this.submitted.emit();
  }
}
