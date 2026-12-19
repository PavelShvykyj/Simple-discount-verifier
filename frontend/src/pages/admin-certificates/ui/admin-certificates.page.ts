import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import {
  AbstractControl,
  AsyncValidatorFn,
  FormControl,
  FormGroup,
  ReactiveFormsModule,
  ValidationErrors,
  ValidatorFn,
  Validators,
} from '@angular/forms';
import { Router } from '@angular/router';
import {
  IonButton,
  IonButtons,
  IonCard,
  IonCardContent,
  IonCol,
  IonContent,
  IonGrid,
  IonHeader,
  IonIcon,
  IonInput,
  IonInputOtp,
  IonNote,
  IonRow,
  IonSpinner,
  IonText,
  IonTextarea,
  IonTitle,
  IonToolbar,
} from '@ionic/angular/standalone';
import { addIcons } from 'ionicons';
import { searchOutline, checkmarkCircle } from 'ionicons/icons';
import {
  catchError,
  debounceTime,
  map,
  of,
  switchMap,
  take,
  timer,
} from 'rxjs';

import { AdminCertificatesApi } from '../../../entities/certificate/api/admin-certificates.api';
import {
  createCertificateCode,
  createVisibleCertificateCode,
} from '../../../entities/certificate/model/certificate-code';
import {
  CertificateHistoryPage,
  CertificateState,
} from '../../../entities/certificate/model/certificate.types';
import { AdminCustomerProfilesApi } from '../../../entities/customer-profile/api/admin-customer-profiles.api';
import { CUSTOMER_PROFILE_FORM_CONFIG } from '../../../entities/customer-profile/model/customer-profile-form.config';
import {
  CustomerProfile,
  CustomerProfileFieldConfig,
} from '../../../entities/customer-profile/model/customer-profile.types';
import type { ApiErrorMessage } from '../../../shared/lib/api-error/api-error';
import {
  EMPTY_PHONE_MESSAGE,
  INVALID_UKRAINIAN_PHONE_MESSAGE,
  normalizeUkrainianPhone,
} from '../../../shared/lib/phone/ukrainian-phone';
import {
  nineDigitPhoneBodyValidator,
  ukrainianPhoneBodyStartDigitValidator,
} from '../../../shared/lib/phone/ukrainian-phone.validators';
import { ThemeModeSelectorComponent } from '../../../shared/theme/ui/theme-mode-selector.component';
import { DisabledButtonColorDirective } from '../../../shared/ui/disabled-button-color/disabled-button-color.directive';
import { AppToastService } from '../../../shared/ui/toast/app-toast.service';
import { CertificateIssuanceDraftService } from '../model/certificate-issuance-draft.service';
import { CertificateNumberInputComponent } from './certificate-number-input.component';

const ACTIVATION_CODE_LENGTH = 2;
const ACTIVATION_SMS_ERROR_MESSAGE = 'Не вдалося надіслати код.';
const ISSUE_ERROR_MESSAGE = 'Не вдалося видати сертифікат.';
const PHONE_BODY_INVALID_MESSAGE = 'Введіть 9 цифр номера після +380.';
const PHONE_NOT_UKRAINIAN_MESSAGE = 'Введіть український номер телефону.';

type ProfileLookupStatus = 'idle' | 'pending' | 'found' | 'notFound' | 'unavailable';

interface CertificateLookup {
  readonly current: CertificateState;
  readonly allowedTransitions: CertificateHistoryPage['allowedTransitions'];
  readonly isIssuable: boolean;
}

interface CustomerProfileFormFieldView {
  readonly config: CustomerProfileFieldConfig;
  readonly control: FormControl<string>;
  readonly errorText: ReturnType<typeof computed<string>>;
  readonly touched: ReturnType<typeof computed<boolean>>;
  readonly invalid: ReturnType<typeof computed<boolean>>;
  readonly isTextarea: boolean;
  readonly isDate: boolean;
  readonly inputType: 'date' | 'text';
  readonly showCounter: boolean;
  readonly maxLength: number | null;
  readonly autocomplete: string | null;
}

@Component({
  selector: 'app-admin-certificates-page',
  imports: [
    DisabledButtonColorDirective,
    CertificateNumberInputComponent,
    IonButton,
    IonButtons,
    IonCard,
    IonCardContent,
    IonCol,
    IonContent,
    IonGrid,
    IonHeader,
    IonIcon,
    IonInput,
    IonInputOtp,
    IonNote,
    IonRow,
    IonSpinner,
    IonText,
    IonTextarea,
    IonTitle,
    IonToolbar,
    ReactiveFormsModule,
    ThemeModeSelectorComponent,
  ],
  templateUrl: './admin-certificates.page.html',
  styleUrl: './admin-certificates.page.scss',
})
export class AdminCertificatesPage {
  private readonly certificateApi = inject(AdminCertificatesApi);
  private readonly customerProfileApi = inject(AdminCustomerProfilesApi);
  private readonly destroyRef = inject(DestroyRef);
  private readonly router = inject(Router);
  private readonly toast = inject(AppToastService);
  private readonly issuanceDraft = inject(CertificateIssuanceDraftService);
  private readonly activationCodeCandidate = signal<string | null>(null);
  private profilePrefilledAnswers: Readonly<Record<string, string>> = {};

  protected readonly isIssuing = signal(false);
  protected readonly isSendingActivationCode = signal(false);
  protected readonly isActivationCodeSent = signal(false);
  protected readonly profileLookupStatus = signal<ProfileLookupStatus>('idle');
  protected readonly certificateLookup = signal<CertificateLookup | null>(null);

  protected readonly batchControl = new FormControl('', {
    nonNullable: true,
    validators: [Validators.required, Validators.pattern(/^\d{2}$/), positiveBatchValidator],
  });
  protected readonly numberControl = new FormControl('', {
    nonNullable: true,
    validators: [Validators.required, Validators.pattern(/^\d{6}$/), Validators.min(1000)],
  });
  protected readonly certificateForm = new FormGroup(
    {
      batch: this.batchControl,
      number: this.numberControl,
    },
    { validators: certificatePartsValidator },
  );

  protected readonly phoneControl = new FormControl('', {
    nonNullable: true,
    validators: [
      requiredTrimmedValidator,
      nineDigitPhoneBodyValidator,
      ukrainianPhoneBodyStartDigitValidator,
    ],
  });
  protected readonly activationCodeControl = new FormControl('', {
    nonNullable: true,
    validators: [Validators.required, Validators.pattern(/^\d{2}$/)],
  });
  private readonly answerControls = createAnswerControls();
  protected readonly answerForm = new FormGroup(this.answerControls);
  protected readonly issuanceForm = new FormGroup({
    certificate: this.certificateForm,
    phone: this.phoneControl,
    answers: this.answerForm,
  });
  private readonly certificateFormEvent = toSignal(
    this.certificateForm.events.pipe(takeUntilDestroyed(this.destroyRef)),
  );
  private readonly issuanceFormEvent = toSignal(
    this.issuanceForm.events.pipe(takeUntilDestroyed(this.destroyRef)),
  );
  private readonly phoneControlEvent = toSignal(
    this.phoneControl.events.pipe(takeUntilDestroyed(this.destroyRef)),
  );
  private readonly activationCodeControlEvent = toSignal(
    this.activationCodeControl.events.pipe(takeUntilDestroyed(this.destroyRef)),
  );

  protected readonly fieldViews: readonly CustomerProfileFormFieldView[] =
    CUSTOMER_PROFILE_FORM_CONFIG.questionnaire.fields.map((config: CustomerProfileFieldConfig) => {
      const control = this.answerControls[config.code];
      const controlEvent = toSignal(control.events.pipe(takeUntilDestroyed(this.destroyRef)));
      return {
        config,
        control,
        errorText: computed(() => {
          controlEvent();
          return getFieldErrorText(config, control);
        }),
        touched: computed(() => {
          controlEvent();
          return control.touched;
        }),
        invalid: computed(() => {
          controlEvent();
          return control.touched && control.invalid;
        }),
        isTextarea: config.form.control === 'textarea',
        isDate: config.type === 'date',
        inputType: config.type === 'date' ? 'date' : 'text',
        showCounter: config.maxLength !== undefined,
        maxLength: config.maxLength ?? null,
        autocomplete: config.form.autocomplete ?? null,
      };
    });

  protected readonly numberErrorText = computed(() => {
    this.certificateFormEvent();
    return this.numberControl.hasError('min')
      ? 'Номер сертифіката має бути не менше 1000.'
      : '';
  });

  protected readonly isCertificatePending = computed(() => {
    this.certificateFormEvent();
    return this.certificateForm.pending;
  });
  protected readonly certificateCode = computed(() => {
    this.certificateFormEvent();
    return createCertificateCode(this.batchControl.value, this.numberControl.value);
  });
  protected readonly isActivationCodeMatched = computed(() => {
    this.activationCodeControlEvent();
    return (
      this.isActivationCodeSent() &&
      this.activationCodeCandidate() !== null &&
      this.activationCodeControl.value === this.activationCodeCandidate()
    );
  });
  protected readonly isActivationCodeMismatch = computed(() => {
    this.activationCodeControlEvent();
    return (
      this.isActivationCodeSent() &&
      this.activationCodeControl.valid &&
      this.activationCodeControl.value.length === ACTIVATION_CODE_LENGTH &&
      !this.isActivationCodeMatched()
    );
  });
  protected readonly canSendActivationCode = computed(() => {
    this.phoneControlEvent();
    return (
      this.phoneControl.valid &&
      this.profileLookupStatus() === 'notFound' &&
      !this.isActivationCodeMatched() &&
      !this.isSendingActivationCode() &&
      !this.isIssuing()
    );
  });
  protected readonly activationCodeButtonText = computed(() => {
    if (this.isSendingActivationCode()) {
      return 'Надсилаємо код...';
    }

    return this.isActivationCodeSent() ? 'Надіслати код ще раз' : 'Надіслати код';
  });
  protected readonly phoneErrorText = computed(() => {
    this.phoneControlEvent();
    return getPhoneErrorText(this.phoneControl);
  });
  protected readonly phoneInvalid = computed(() => {
    this.phoneControlEvent();
    return this.phoneControl.touched && this.phoneControl.invalid;
  });
  protected readonly phoneConfirmed = computed(
    () => this.profileLookupStatus() === 'found' || this.isActivationCodeMatched(),
  );
  protected readonly profileLookupPending = computed(
    () => this.profileLookupStatus() === 'pending',
  );
  protected readonly profileLookupFound = computed(
    () => this.profileLookupStatus() === 'found',
  );
  protected readonly profileLookupUnavailable = computed(
    () => this.profileLookupStatus() === 'unavailable',
  );
  protected readonly profileLookupNotFound = computed(
    () => this.profileLookupStatus() === 'notFound',
  );
  protected readonly shouldShowActivationCode = computed(
    () => this.isActivationCodeSent() && !this.isActivationCodeMatched(),
  );
  protected readonly canSubmit = computed(() => {
    this.issuanceFormEvent();
    return (
      this.issuanceForm.valid &&
      this.certificateLookup()?.isIssuable === true &&
      !this.isIssuing() &&
      !this.isSendingActivationCode() &&
      (this.profileLookupStatus() === 'found' || this.isActivationCodeMatched())
    );
  });
  protected readonly certificateHelperText = computed(() => {
    this.certificateFormEvent();
    if (this.certificateForm.pending) {
      return 'Перевіряємо сертифікат...';
    }

    const lookup = this.certificateLookup();
    if (lookup !== null) {
      const stateLabel =
        lookup.current.state === 'AtBranch'
          ? 'на філії'
          : lookup.current.state === 'WithCustomer'
            ? 'у клієнта'
            : 'у офіціанта';
      return `Номінал: ${lookup.current.nominal} · Стан: ${stateLabel}.`;
    }

    if (this.certificateForm.hasError('certificateNotFound')) {
      return 'Сертифікат не знайдено. Перевірте введений код.';
    }

    if (this.certificateForm.hasError('certificateUnavailable')) {
      return 'Не вдалося перевірити сертифікат. Виправте номер або повторіть спробу.';
    }

    if (this.certificateForm.hasError('certificateNotIssuable')) {
      return 'Цей сертифікат зараз не можна видати.';
    }

    return 'Введіть або проскануйте код сертифіката.';
  });
  protected readonly certificateHelperColor = computed(() => {
    this.certificateFormEvent();
    if (this.certificateForm.hasError('certificateNotFound')) {
      return 'danger';
    }

    if (
      this.certificateForm.hasError('certificateUnavailable') ||
      this.certificateForm.hasError('certificateNotIssuable')
    ) {
      return 'warning';
    }

    return this.certificateLookup()?.isIssuable ? 'success' : 'medium';
  });

  constructor() {
    addIcons({ checkmarkCircle, searchOutline });
    this.certificateForm.addAsyncValidators(this.validateCertificate());

    this.batchControl.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((value) => this.normalizeDigits(this.batchControl, value, 2));
    this.numberControl.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((value) => this.normalizeDigits(this.numberControl, value, 6));
    this.activationCodeControl.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((value) => this.normalizeDigits(this.activationCodeControl, value, 2));

    this.certificateForm.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.certificateLookup.set(null));
    this.phoneControl.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => {
        this.clearProfilePrefilledAnswers();
        this.resetActivationCode();
        this.profileLookupStatus.set('idle');
      });

    this.phoneControl.valueChanges
      .pipe(
        debounceTime(300),
        map((value) => normalizeUkrainianPhone(value)),
        switchMap((phone) => {
          if (phone === null) {
            return of({
              status: 'idle' as const,
              phone: null,
              profile: null,
              answerBaseline: {},
            });
          }

          this.profileLookupStatus.set('pending');
          const answerBaseline = this.answerForm.getRawValue();
          return this.customerProfileApi.getByPhone(phone).pipe(
            map((profile) => ({
              status: 'found' as const,
              phone,
              profile,
              answerBaseline,
            })),
            catchError((error: unknown) =>
              of({
                status:
                  error instanceof HttpErrorResponse && error.status === 404
                    ? ('notFound' as const)
                    : ('unavailable' as const),
                phone,
                profile: null,
                answerBaseline,
              }),
            ),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe(({ status, phone, profile, answerBaseline }) => {
        if (phone !== null && normalizeUkrainianPhone(this.phoneControl.value) !== phone) {
          return;
        }

        this.profileLookupStatus.set(status);
        if (profile !== null) {
          this.patchUntouchedAnswers(profile, answerBaseline);
        }
      });

    const draft = this.issuanceDraft.get();
    if (draft !== null) {
      this.issuanceForm.patchValue(draft);
      this.issuanceForm.markAsDirty();
      for (const control of Object.values(this.answerControls)) {
        control.markAsDirty();
      }
    }
  }

  protected openHistory(): void {
    this.saveDraft();
    const code = createVisibleCertificateCode(
      this.batchControl.value,
      this.numberControl.value,
    );
    void this.router.navigate(['/admin/certificates/history'], {
      queryParams: code === null ? undefined : { code },
    });
  }

  protected sendActivationCode(): void {
    if (!this.canSendActivationCode()) {
      return;
    }

    const phone = normalizeUkrainianPhone(this.phoneControl.value);
    if (phone === null) {
      return;
    }

    const code = this.activationCodeCandidate() ?? createActivationCode();
    this.activationCodeCandidate.set(code);
    this.isSendingActivationCode.set(true);

    this.customerProfileApi
      .sendActivationCodeSms({ phone, code })
      .pipe(take(1), takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.isSendingActivationCode.set(false);
          if (
            this.activationCodeCandidate() === code &&
            normalizeUkrainianPhone(this.phoneControl.value) === phone
          ) {
            this.isActivationCodeSent.set(true);
          }
        },
        error: (error: unknown) => {
          this.isSendingActivationCode.set(false);
          void this.toast.showError(
            toApiErrorMessage(error, ACTIVATION_SMS_ERROR_MESSAGE),
            ACTIVATION_SMS_ERROR_MESSAGE,
          );
        },
      });
  }

  protected submit(event: Event): void {
    event.preventDefault();
    this.issuanceForm.markAllAsTouched();
    this.issuanceForm.updateValueAndValidity();

    if (!this.canSubmit()) {
      return;
    }

    const code = this.getCertificateCode();
    const current = this.certificateLookup()?.current;
    const phone = normalizeUkrainianPhone(this.phoneControl.value);
    const customerName = this.answerControls['fullName'].value.trim();
    if (code === null || current === undefined || phone === null || customerName.length === 0) {
      void this.toast.showError(INVALID_UKRAINIAN_PHONE_MESSAGE);
      return;
    }

    this.isIssuing.set(true);
    this.issuanceForm.disable({ emitEvent: false });
    this.certificateApi
      .issue({
        code,
        expectedStateVersion: current.stateVersion,
        customerPhone: phone,
        customerName,
        answers: CUSTOMER_PROFILE_FORM_CONFIG.questionnaire.fields.map((field) => ({
          code: field.code,
          value: toAnswerValue(this.answerControls[field.code].value),
        })),
      })
      .pipe(take(1), takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (state) => {
          this.isIssuing.set(false);
          this.issuanceForm.enable({ emitEvent: false });
          this.certificateLookup.set({
            current: state,
            allowedTransitions: this.certificateLookup()?.allowedTransitions ?? null,
            isIssuable: false,
          });
          this.certificateForm.setErrors({ certificateNotIssuable: true });
          void this.toast.showSuccess('Сертифікат видано.');
        },
        error: (error: unknown) => {
          this.isIssuing.set(false);
          this.issuanceForm.enable({ emitEvent: false });
          if (isCertificateStateConflict(error)) {
            this.certificateLookup.set(null);
            this.certificateForm.updateValueAndValidity();
            void this.toast.showWarning('Стан сертифіката змінився. Перевірте оновлені дані.');
            return;
          }

          void this.toast.showError(toApiErrorMessage(error, ISSUE_ERROR_MESSAGE), ISSUE_ERROR_MESSAGE);
        },
      });
  }

  private validateCertificate(): AsyncValidatorFn {
    return (control) => {
      if (control.invalid) {
        return of(null);
      }

      const code = createCertificateCode(
        String(control.get('batch')?.value ?? ''),
        String(control.get('number')?.value ?? ''),
      );
      if (code === null) {
        return of(null);
      }

      return timer(300).pipe(
        switchMap(() => this.certificateApi.history(code)),
        map((page) => {
          const isIssuable =
            page.current.state === 'AtBranch' &&
            page.allowedTransitions?.AtBranch?.includes('WithCustomer') === true;
          this.certificateLookup.set({
            current: page.current,
            allowedTransitions: page.allowedTransitions,
            isIssuable,
          });
          return isIssuable ? null : { certificateNotIssuable: true };
        }),
        catchError((error: unknown) => {
          this.certificateLookup.set(null);
          return of(
            error instanceof HttpErrorResponse &&
              error.error?.error?.code === 'certificate_not_found'
              ? { certificateNotFound: true }
              : { certificateUnavailable: true },
          );
        }),
      );
    };
  }

  private patchUntouchedAnswers(
    profile: CustomerProfile,
    answerBaseline: Readonly<Record<string, string>>,
  ): void {
    const prefilledAnswers: Record<string, string> = {};
    for (const field of CUSTOMER_PROFILE_FORM_CONFIG.questionnaire.fields) {
      const answer = profile.answers.find((item) => item.code === field.code);
      const value = answer?.value ?? '';
      const control = this.answerControls[field.code];
      const baseline = answerBaseline[field.code] ?? '';
      if (
        control.dirty ||
        baseline.trim().length > 0 ||
        control.value !== baseline
      ) {
        continue;
      }

      control.setValue(value, { emitEvent: false });
      prefilledAnswers[field.code] = value;
    }
    this.profilePrefilledAnswers = prefilledAnswers;
  }

  private clearProfilePrefilledAnswers(): void {
    for (const field of CUSTOMER_PROFILE_FORM_CONFIG.questionnaire.fields) {
      const control = this.answerControls[field.code];
      if (control.value === this.profilePrefilledAnswers[field.code]) {
        control.setValue('', { emitEvent: false });
      }
    }
    this.profilePrefilledAnswers = {};
  }

  private normalizeDigits(control: FormControl<string>, value: string, length: number): void {
    const normalized = String(value ?? '')
      .replace(/\D/g, '')
      .slice(0, length);
    if (normalized !== value) {
      control.setValue(normalized, { emitEvent: false });
    }
  }

  private resetActivationCode(): void {
    this.activationCodeCandidate.set(null);
    this.isActivationCodeSent.set(false);
    this.activationCodeControl.reset('', { emitEvent: false });
    this.activationCodeControl.markAsPristine();
    this.activationCodeControl.markAsUntouched();
  }

  private getCertificateCode(): string | null {
    return createCertificateCode(this.batchControl.value, this.numberControl.value);
  }

  private saveDraft(): void {
    this.issuanceDraft.save(this.issuanceForm.getRawValue());
  }
}

function createAnswerControls(): Record<string, FormControl<string>> {
  return CUSTOMER_PROFILE_FORM_CONFIG.questionnaire.fields.reduce<
    Record<string, FormControl<string>>
  >((controls, field) => {
    controls[field.code] = new FormControl('', {
      nonNullable: true,
      validators: createFieldValidators(field),
    });
    return controls;
  }, {});
}

function createFieldValidators(field: CustomerProfileFieldConfig): ValidatorFn[] {
  const validators: ValidatorFn[] = [];
  if (field.required) {
    validators.push(requiredTrimmedValidator);
  }
  if (field.minLength !== undefined) {
    validators.push(Validators.minLength(field.minLength));
  }
  if (field.maxLength !== undefined) {
    validators.push(Validators.maxLength(field.maxLength));
  }
  if (field.type === 'date') {
    validators.push(dateValueValidator);
  }
  return validators;
}

function requiredTrimmedValidator(control: AbstractControl): ValidationErrors | null {
  return String(control.value ?? '').trim().length > 0 ? null : { required: true };
}

function positiveBatchValidator(control: AbstractControl): ValidationErrors | null {
  const value = String(control.value ?? '');
  return /^\d{2}$/.test(value) && Number(value) > 0 ? null : { positiveBatch: true };
}


function certificatePartsValidator(control: AbstractControl): ValidationErrors | null {
  const batch = String(control.get('batch')?.value ?? '');
  const number = String(control.get('number')?.value ?? '');
  return createCertificateCode(batch, number) === null ? { certificateParts: true } : null;
}

function dateValueValidator(control: AbstractControl): ValidationErrors | null {
  const value = String(control.value ?? '').trim();
  return value.length === 0 || /^\d{4}-\d{2}-\d{2}$/.test(value) ? null : { date: true };
}

function getPhoneErrorText(control: AbstractControl): string {
  if (control.hasError('required')) {
    return EMPTY_PHONE_MESSAGE;
  }
  if (control.hasError('phoneBodyFormat')) {
    return PHONE_BODY_INVALID_MESSAGE;
  }
  if (control.hasError('ukrainianPhone')) {
    return PHONE_NOT_UKRAINIAN_MESSAGE;
  }
  return '';
}

function getFieldErrorText(field: CustomerProfileFieldConfig, control: AbstractControl): string {
  if (control.hasError('required')) {
    return `${field.label} обов'язкове поле.`;
  }
  if (control.hasError('minlength')) {
    return `Мінімальна довжина: ${field.minLength}.`;
  }
  if (control.hasError('maxlength')) {
    return `Максимальна довжина: ${field.maxLength}.`;
  }
  if (control.hasError('date')) {
    return 'Вкажіть дату у форматі РРРР-ММ-ДД.';
  }
  return '';
}

function toAnswerValue(value: string): string | null {
  const trimmed = value.trim();
  return trimmed.length > 0 ? trimmed : null;
}

function createActivationCode(): string {
  return Math.floor(Math.random() * 100)
    .toString()
    .padStart(ACTIVATION_CODE_LENGTH, '0');
}

function isCertificateStateConflict(error: unknown): boolean {
  if (!(error instanceof HttpErrorResponse) || error.status !== 409) {
    return false;
  }
  const code = error.error?.error?.code;
  return code === 'state_version_conflict' || code === 'invalid_transition';
}

function toApiErrorMessage(error: unknown, fallbackMessage: string): ApiErrorMessage {
  if (error instanceof HttpErrorResponse && isApiErrorMessage(error.error)) {
    return error.error;
  }
  return fallbackMessage;
}

function isApiErrorMessage(value: unknown): value is ApiErrorMessage {
  if (typeof value === 'string') {
    return true;
  }
  if (typeof value !== 'object' || value === null) {
    return false;
  }
  return (
    'error' in value ||
    'Error' in value ||
    'message' in value ||
    'Message' in value ||
    'code' in value ||
    'Code' in value ||
    'correlationId' in value ||
    'CorrelationId' in value
  );
}
