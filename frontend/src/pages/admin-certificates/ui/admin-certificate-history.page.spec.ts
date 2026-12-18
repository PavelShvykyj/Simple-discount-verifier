import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component, input, NO_ERRORS_SCHEMA, output } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';

import { CertificateHistoryPage } from '../../../entities/certificate/model/certificate.types';
import type { AdminCertificateHistoryPage } from './admin-certificate-history.page';

function mockIonicComponents(): void {
  const components = [
    'IonActionSheet',
    'IonBackButton',
    'IonButton',
    'IonButtons',
    'IonCol',
    'IonContent',
    'IonGrid',
    'IonHeader',
    'IonIcon',
    'IonItem',
    'IonLabel',
    'IonList',
    'IonNote',
    'IonRefresher',
    'IonRefresherContent',
    'IonRow',
    'IonSearchbar',
    'IonSpinner',
    'IonText',
    'IonTitle',
    'IonToolbar',
  ];
  // The Node test runner cannot load Ionic's component directory as an ES module.
  vi.doMock('@ionic/angular/standalone', () =>
    Object.fromEntries(components.map((name) => [name, class {}])),
  );
}

const historyApi = '/api/backoffice/certificates/history';
const current: CertificateHistoryPage['current'] = {
  code: '000123',
  nominal: '100.00',
  stateVersion: '9999999999999999998',
  effectiveAtUtc: '2026-12-18T12:00:00Z',
  state: 'WithCustomer',
  customerName: 'Олена',
  customerPhone: '+380000000000',
};

@Component({ selector: 'app-submit-search-field', template: '' })
class SearchFieldStub {
  readonly initialValue = input('');
  readonly submitted = output<string>();
  readonly cleared = output<void>();
}

describe('AdminCertificateHistoryPage', () => {
  let harness: RouterTestingHarness;
  let http: HttpTestingController;
  let HistoryPage: typeof AdminCertificateHistoryPage;

  beforeAll(async () => {
    mockIonicComponents();
    ({ AdminCertificateHistoryPage: HistoryPage } =
      await import('./admin-certificate-history.page'));
  });

  afterAll(() => vi.doUnmock('@ionic/angular/standalone'));

  beforeEach(async () => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: 'history', component: HistoryPage }]),
        provideHttpClient(),
        provideHttpClientTesting(),
      ],
    }).overrideComponent(HistoryPage, {
      set: { imports: [SearchFieldStub], schemas: [NO_ERRORS_SCHEMA] },
    });
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
  });

  afterEach(() => http.verify());

  it('syncs the search field with the URL when opening, submitting and clearing a search', async () => {
    await harness.navigateByUrl('/history?code=000123');
    firstPage();
    const field = harness
      .routeDebugElement!.query(By.directive(SearchFieldStub))
      .injector.get(SearchFieldStub);
    expect(field.initialValue()).toBe('000123');

    field.submitted.emit('000456');
    await harness.fixture.whenStable();
    http.expectOne(`${historyApi}?code=000456`).flush({
      current: { ...current, code: '000456' },
      items: [],
      allowedTransitions: {},
      nextCursor: null,
    });
    harness.detectChanges();
    expect(field.initialValue()).toBe('000456');
    expect(TestBed.inject(Router).url).toBe('/history?code=000456');

    field.cleared.emit();
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(field.initialValue()).toBe('');
    expect(TestBed.inject(Router).url).toBe('/history');
    expect(harness.routeNativeElement!.querySelector('.certificate-summary')).toBeNull();
  });

  it('tells the user to correct an invalid code without offering to retry it', async () => {
    await harness.navigateByUrl('/history?code=AB%2F12');
    http
      .expectOne((request) => request.url === historyApi && request.params.get('code') === 'AB/12')
      .flush({ error: { code: 'invalid_request' } }, { status: 400, statusText: 'Bad Request' });
    harness.detectChanges();

    const page = harness.routeNativeElement!;
    expect(page.querySelector('[role="alert"]')?.textContent).toContain('Некоректний код');
    expect(page.textContent).not.toContain('Повторити пошук');
  });

  it('keeps the first summary and inserts the warning between records from different pages', async () => {
    await harness.navigateByUrl('/history?code=000123');
    firstPage();
    const button = paginationButton();
    button.tabIndex = 0;
    button.focus();
    button.click();
    await harness.fixture.whenStable();
    const older = { ...current, state: 'AtBranch', stateVersion: '9999999999999999999' } as const;
    http.expectOne(`${historyApi}?code=000123&cursor=next`).flush({
      current: { ...current, state: 'WithWaiter', stateVersion: '9999999999999999997' },
      items: [older],
      allowedTransitions: {},
      nextCursor: null,
    });
    harness.detectChanges();
    TestBed.tick();
    await harness.fixture.whenStable();

    const page = harness.routeNativeElement!;
    expect(page.querySelector('.certificate-summary')?.textContent).toContain('У клієнта');
    const records = page.querySelectorAll('ion-list > ion-item');
    expect(records).toHaveLength(3);
    expect(records[0].textContent).toContain('Видано клієнту');
    expect(records[1].textContent).toContain('Порушення циклу');
    expect(records[2].textContent).toContain('Зареєстровано');
    expect(records[2].getAttribute('aria-describedby')).toBe(records[1].querySelector('[id]')?.id);
    expect(document.activeElement).toBe(records[2]);
  });

  it('starts from the first page when the API rejects a continuation token', async () => {
    await harness.navigateByUrl('/history?code=000123');
    firstPage();
    paginationButton().click();
    http
      .expectOne(`${historyApi}?code=000123&cursor=next`)
      .flush({ error: { code: 'invalid_cursor' } }, { status: 400, statusText: 'Bad Request' });
    harness.detectChanges();

    const restart = paginationButton();
    expect(restart.textContent).toContain('Оновити історію');
    restart.click();
    const newer = {
      code: current.code,
      nominal: current.nominal,
      effectiveAtUtc: '2026-12-18T13:00:00Z',
      state: 'AtBranch',
      stateVersion: '9999999999999999996',
      branchName: 'Позняки',
      branchCode: 'F03',
    };
    http.expectOne(`${historyApi}?code=000123`).flush({
      current: newer,
      items: [newer],
      allowedTransitions: {},
      nextCursor: null,
    });
    harness.detectChanges();

    const page = harness.routeNativeElement!;
    const records = page.querySelectorAll('ion-list > ion-item');
    expect(records).toHaveLength(1);
    expect(records[0].textContent).toContain('Повернено на філію');
    expect(page.querySelector('.certificate-summary')?.textContent).toContain('Позняки (F03)');
  });

  function firstPage(): void {
    http.expectOne(`${historyApi}?code=000123`).flush({
      current,
      items: [current],
      allowedTransitions: {},
      nextCursor: 'next',
    });
    harness.detectChanges();
  }

  function paginationButton(): HTMLElement {
    return harness.routeNativeElement!.querySelector('ion-button[expand="block"]')!;
  }
});
