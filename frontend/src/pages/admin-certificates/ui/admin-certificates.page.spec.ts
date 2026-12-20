import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { Observable, of, Subject, throwError } from 'rxjs';

import type {
  CertificateIssueRequest,
  CertificateState,
} from '../../../entities/certificate/model/certificate.types';
import type { CustomerProfile } from '../../../entities/customer-profile/model/customer-profile.types';

class AdminCertificatesApiStub {
  history = vi.fn<(code: string) => Observable<unknown>>();
  issue = vi.fn<(request: CertificateIssueRequest) => Observable<CertificateState>>();
}

class AdminCustomerProfilesApiStub {
  getByPhone = vi.fn<(phone: string) => Observable<CustomerProfile>>();
  sendActivationCodeSms = vi.fn<() => Observable<void>>();
}

const availableCertificate: CertificateState = {
  code: 'GC2-0046934',
  nominal: '170.00',
  stateVersion: '9999999999999999999',
  effectiveAtUtc: '2026-12-01T08:00:00Z',
  state: 'AtBranch',
};

describe('AdminCertificatesPage', () => {
  let certificateApi: AdminCertificatesApiStub;
  let customerApi: AdminCustomerProfilesApiStub;
  let toast: {
    showSuccess: ReturnType<typeof vi.fn>;
    showWarning: ReturnType<typeof vi.fn>;
    showError: ReturnType<typeof vi.fn>;
  };
  let router: { navigate: ReturnType<typeof vi.fn> };
  let AdminCertificatesApi: new () => unknown;
  let AdminCustomerProfilesApi: new () => unknown;
  let AppToastService: new () => unknown;
  let ModalController: new () => unknown;
  let AdminCertificatesPage: new () => unknown;
  let page: unknown;

  beforeEach(async () => {
    vi.useFakeTimers();
    vi.resetModules();
    certificateApi = new AdminCertificatesApiStub();
    customerApi = new AdminCustomerProfilesApiStub();
    toast = {
      showSuccess: vi.fn(() => Promise.resolve()),
      showWarning: vi.fn(() => Promise.resolve()),
      showError: vi.fn(() => Promise.resolve()),
    };
    router = { navigate: vi.fn(() => Promise.resolve(true)) };

    vi.doMock('@ionic/angular/standalone', () => {
      const names = [
        'IonActionSheet',
        'IonButton',
        'IonButtons',
        'IonCard',
        'IonCardContent',
        'IonCol',
        'IonContent',
        'IonGrid',
        'IonHeader',
        'IonIcon',
        'IonInput',
        'IonInputOtp',
        'IonNote',
        'IonRow',
        'IonSpinner',
        'IonText',
        'IonTextarea',
        'IonTitle',
        'IonToolbar',
      ];
      return {
        ...Object.fromEntries(names.map((name) => [name, class {}])),
        ModalController: class {},
        ToastController: class {},
      };
    });

    ({ AdminCertificatesApi } =
      await import('../../../entities/certificate/api/admin-certificates.api'));
    ({ AdminCustomerProfilesApi } =
      await import('../../../entities/customer-profile/api/admin-customer-profiles.api'));
    ({ AppToastService } = await import('../../../shared/ui/toast/app-toast.service'));
    ({ ModalController } = await import('@ionic/angular/standalone'));
    ({ AdminCertificatesPage } = await import('./admin-certificates.page'));

    TestBed.configureTestingModule({
      providers: [
        { provide: AdminCertificatesApi, useValue: certificateApi },
        { provide: AdminCustomerProfilesApi, useValue: customerApi },
        { provide: AppToastService, useValue: toast },
        { provide: ModalController, useValue: { create: vi.fn() } },
        { provide: (await import('@angular/router')).Router, useValue: router },
      ],
    });
    page = TestBed.runInInjectionContext(() => new AdminCertificatesPage());
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.doUnmock('@ionic/angular/standalone');
  });

  it('builds the full certificate code and enables issuance for an available certificate', async () => {
    certificateApi.history.mockReturnValue(
      of({
        current: availableCertificate,
        items: [availableCertificate],
        nextCursor: null,
        allowedTransitions: { AtBranch: ['WithCustomer'] },
      }),
    );

    setCertificate(page, '2', '4693');
    await vi.advanceTimersByTimeAsync(300);

    expect(certificateApi.history).toHaveBeenCalledWith('GC2-0046934');
    expect(getCertificateForm(page).valid).toBe(true);
    expect(getLookup(page)?.isIssuable).toBe(true);
  });

  it('opens history with the printed code and restores the unpadded draft on return', () => {
    setCertificate(page, '2', '4693');
    (page as { openHistory: () => void }).openHistory();
    expect(router.navigate).toHaveBeenCalledWith(['/admin/certificates/history'], {
      queryParams: { code: '2-4693' },
    });

    const returnedPage = TestBed.runInInjectionContext(() => new AdminCertificatesPage());
    expect(getBatchControl(returnedPage).value).toBe('2');
    expect(getNumberControl(returnedPage).value).toBe('4693');
  });

  it('reports an absent certificate without turning transport errors into 404', async () => {
    certificateApi.history
      .mockReturnValueOnce(
        throwError(
          () =>
            new HttpErrorResponse({
              status: 404,
              error: { error: { code: 'certificate_not_found' } },
            }),
        ),
      )
      .mockReturnValueOnce(
        throwError(
          () =>
            new HttpErrorResponse({
              status: 503,
              error: { error: { code: 'storage_unavailable' } },
            }),
        ),
      );

    setCertificate(page, '2', '4693');
    await vi.advanceTimersByTimeAsync(300);
    expect(getCertificateForm(page).hasError('certificateNotFound')).toBe(true);

    getNumberControl(page).setValue('4694');
    await vi.advanceTimersByTimeAsync(300);
    expect(getCertificateForm(page).hasError('certificateUnavailable')).toBe(true);
    expect(getCertificateForm(page).hasError('certificateNotFound')).toBe(false);
  });

  it('enables issuance after prefill without edits or SMS', async () => {
    certificateApi.history.mockReturnValue(
      of({
        current: availableCertificate,
        items: [availableCertificate],
        nextCursor: null,
        allowedTransitions: { AtBranch: ['WithCustomer'] },
      }),
    );
    customerApi.getByPhone.mockReturnValue(
      of({
        phone: '+380501234567',
        physicalCardNumber: '4820001234565',
        answers: [
          { code: 'fullName', name: 'ФИО', value: 'Олена Коваленко' },
          { code: 'birthDate', name: 'Дата', value: '1990-04-15' },
          { code: 'favoriteDish', name: 'Страва', value: 'Борщ' },
        ],
        createdAt: '2026-01-01T00:00:00Z',
        updatedAt: '2026-01-01T00:00:00Z',
      }),
    );

    setCertificate(page, '2', '4693');
    await vi.advanceTimersByTimeAsync(300);
    getPhoneControl(page).setValue('501234567');
    const canSubmit = (page as { canSubmit: () => boolean }).canSubmit;
    expect(canSubmit()).toBe(false);
    await vi.advanceTimersByTimeAsync(300);

    expect(customerApi.getByPhone).toHaveBeenCalledWith('+380501234567');
    expect(getAnswerControl(page, 'fullName').value).toBe('Олена Коваленко');
    expect(getProfileLookupStatus(page)).toBe('found');
    expect(canSendActivationCode(page)).toBe(false);
    expect(canSubmit()).toBe(true);
  });

  it('does not overwrite answers entered while the profile lookup is pending', async () => {
    const lookup = new Subject<CustomerProfile>();
    customerApi.getByPhone.mockReturnValue(lookup);
    getPhoneControl(page).setValue('501234567');
    await vi.advanceTimersByTimeAsync(300);

    getAnswerControl(page, 'fullName').setValue('Інше імʼя');
    lookup.next({
      phone: '+380501234567',
      physicalCardNumber: '4820001234565',
      answers: [
        { code: 'fullName', name: 'ФИО', value: 'Олена Коваленко' },
        { code: 'favoriteDish', name: 'Страва', value: 'Борщ' },
      ],
      createdAt: '2026-01-01T00:00:00Z',
      updatedAt: '2026-01-01T00:00:00Z',
    });

    expect(getAnswerControl(page, 'fullName').value).toBe('Інше імʼя');
    expect(getAnswerControl(page, 'favoriteDish').value).toBe('Борщ');
  });

  it('does not restore a profile answer the user deliberately cleared during lookup', async () => {
    const lookup = new Subject<CustomerProfile>();
    customerApi.getByPhone.mockReturnValue(lookup);
    getPhoneControl(page).setValue('501234567');
    await vi.advanceTimersByTimeAsync(300);

    const fullName = getAnswerControl(page, 'fullName');
    fullName.setValue('Тимчасове імʼя');
    fullName.markAsDirty();
    fullName.setValue('');
    lookup.next({
      phone: '+380501234567',
      physicalCardNumber: '4820001234565',
      answers: [{ code: 'fullName', name: 'ФИО', value: 'Олена Коваленко' }],
      createdAt: '2026-01-01T00:00:00Z',
      updatedAt: '2026-01-01T00:00:00Z',
    });

    expect(fullName.value).toBe('');
  });

  it('rechecks the profile when a phone edit returns to the same normalized number', async () => {
    customerApi.getByPhone.mockReturnValue(
      of({
        phone: '+380501234567',
        physicalCardNumber: '4820001234565',
        answers: [],
        createdAt: '2026-01-01T00:00:00Z',
        updatedAt: '2026-01-01T00:00:00Z',
      }),
    );
    getPhoneControl(page).setValue('501234567');
    await vi.advanceTimersByTimeAsync(300);

    getPhoneControl(page).setValue('501234568');
    getPhoneControl(page).setValue('501234567');
    await vi.advanceTimersByTimeAsync(300);

    expect(customerApi.getByPhone).toHaveBeenCalledTimes(2);
    expect(getProfileLookupStatus(page)).toBe('found');
  });

  it('issues with the current version and questionnaire snapshot', async () => {
    certificateApi.history.mockReturnValue(
      of({
        current: availableCertificate,
        items: [availableCertificate],
        nextCursor: null,
        allowedTransitions: { AtBranch: ['WithCustomer'] },
      }),
    );
    customerApi.getByPhone.mockReturnValue(
      of({
        phone: '+380501234567',
        physicalCardNumber: '4820001234565',
        answers: [{ code: 'fullName', name: 'ФИО', value: 'Олена Коваленко' }],
        createdAt: '2026-01-01T00:00:00Z',
        updatedAt: '2026-01-01T00:00:00Z',
      }),
    );
    certificateApi.issue.mockReturnValue(
      of({
        ...availableCertificate,
        state: 'WithCustomer',
        stateVersion: '9999999999999999998',
        customerPhone: '+380501234567',
        customerName: 'Олена Коваленко',
      }),
    );

    setCertificate(page, '2', '4693');
    getPhoneControl(page).setValue('501234567');
    await vi.advanceTimersByTimeAsync(300);
    submit(page);

    expect(certificateApi.issue).toHaveBeenCalledWith({
      code: 'GC2-0046934',
      expectedStateVersion: '9999999999999999999',
      customerPhone: '+380501234567',
      customerName: 'Олена Коваленко',
      answers: [
        { code: 'fullName', value: 'Олена Коваленко' },
        { code: 'birthDate', value: null },
        { code: 'favoriteDish', value: null },
      ],
    });
  });
});

function setCertificate(page: unknown, batch: string, number: string): void {
  getBatchControl(page).setValue(batch);
  getNumberControl(page).setValue(number);
}

function submit(page: unknown): void {
  (page as { submit: (event: Event) => void }).submit(new Event('submit'));
}

function getBatchControl(page: unknown) {
  return (page as { batchControl: { setValue: (value: string) => void; value: string } })
    .batchControl;
}

function getNumberControl(page: unknown) {
  return (page as { numberControl: { setValue: (value: string) => void; value: string } })
    .numberControl;
}

function getPhoneControl(page: unknown) {
  return (page as { phoneControl: { setValue: (value: string) => void } }).phoneControl;
}

function getCertificateForm(page: unknown) {
  return (page as {
    certificateForm: {
      valid: boolean;
      hasError: (code: string) => boolean;
    };
  }).certificateForm;
}

function getLookup(page: unknown): { isIssuable: boolean } | null {
  return (page as { certificateLookup: () => { isIssuable: boolean } | null }).certificateLookup();
}

function getProfileLookupStatus(page: unknown): string {
  return (page as { profileLookupStatus: () => string }).profileLookupStatus();
}

function canSendActivationCode(page: unknown): boolean {
  return (page as { canSendActivationCode: () => boolean }).canSendActivationCode();
}

function getAnswerControl(page: unknown, code: string) {
  return (
    page as {
      answerControls: Record<
        string,
        { setValue: (value: string) => void; markAsDirty: () => void; value: string }
      >;
    }
  ).answerControls[code];
}
