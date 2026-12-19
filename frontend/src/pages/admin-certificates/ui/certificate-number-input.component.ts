import { Component, computed, effect, inject, input, output, signal } from '@angular/core';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import {
  IonButton,
  IonCard,
  IonCardContent,
  IonIcon,
  IonInputOtp,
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
    IonInputOtp,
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
  readonly heading = input('Введіть або проскануйте код сертифіката.');
  readonly helperText = input('Введіть або проскануйте код сертифіката.');
  readonly helperColor = input('medium');
  readonly errorText = input('');
  readonly pending = input(false);
  readonly submitDisabled = input(false);
  readonly scannerDisabled = input(false);
  readonly submitLabel = input<string | null>(null);
  readonly submitted = output<void>();

  protected readonly helperVisible = computed(
    () =>
      !this.numberInvalid() &&
      (this.pending() ||
        (this.helperText().length > 0 && this.helperText() !== this.heading())),
  );

  private readonly modalController = inject(ModalController);
  private readonly controlRevision = signal(0);
  protected readonly batchValid = computed(() => {
    this.controlRevision();
    return this.batchControl().valid;
  });
  protected readonly batchInvalid = computed(() => {
    this.controlRevision();
    return this.batchControl().touched && this.batchControl().invalid;
  });
  protected readonly numberValid = computed(() => {
    this.controlRevision();
    return this.numberControl().valid;
  });
  protected readonly numberInvalid = computed(() => {
    this.controlRevision();
    return this.numberControl().touched && this.numberControl().invalid;
  });

  constructor() {
    addIcons({ barcodeOutline });
    effect((onCleanup) => {
      const batchSubscription = this.batchControl().events.subscribe(() =>
        this.controlRevision.update((value) => value + 1),
      );
      const numberSubscription = this.numberControl().events.subscribe(() =>
        this.controlRevision.update((value) => value + 1),
      );
      onCleanup(() => {
        batchSubscription.unsubscribe();
        numberSubscription.unsubscribe();
      });
    });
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
