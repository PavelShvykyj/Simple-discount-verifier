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
    http.expectOne('/api/backoffice/certificates/history?code=00Ab%20%2B%2520').flush({});

    api.history('00Ab +%20', 'next+%20').subscribe();
    http
      .expectOne('/api/backoffice/certificates/history?code=00Ab%20%2B%2520&cursor=next%2B%2520')
      .flush({});
    http.verify();
  });
});
