import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { AdminCertificatesApi } from './admin-certificates.api';

describe('AdminCertificatesApi', () => {
  it('keeps the code and cursor intact in the history query', () => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    const api = TestBed.inject(AdminCertificatesApi);
    const http = TestBed.inject(HttpTestingController);

    api.history('00Ab +%20').subscribe();
    http.expectOne('/api/backoffice/certificates/history?certificateCode=00Ab%20%2B%2520').flush({});

    api.history('00Ab +%20', 'next+%20').subscribe();
    http
      .expectOne('/api/backoffice/certificates/history?certificateCode=00Ab%20%2B%2520&cursor=next%2B%2520')
      .flush({});
    http.verify();
  });

  it('posts the complete issuance request', () => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    const api = TestBed.inject(AdminCertificatesApi);
    const http = TestBed.inject(HttpTestingController);
    const request = {
      code: 'GC2-0046934',
      expectedStateVersion: '9999999999999999999',
      customerPhone: '+380501234567',
      customerName: 'Олена Коваленко',
      answers: [
        { code: 'fullName', value: 'Олена Коваленко' },
        { code: 'birthDate', value: null },
      ],
    };

    api.issue(request).subscribe();
    const sent = http.expectOne('/api/backoffice/certificates/issue');
    expect(sent.request.method).toBe('POST');
    expect(sent.request.body).toEqual(request);
    sent.flush({});
    http.verify();
  });
});
