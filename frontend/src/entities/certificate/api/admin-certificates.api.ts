import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';

import {
  CertificateHistoryPage,
  CertificateIssueRequest,
  CertificateState,
} from '../model/certificate.types';

@Injectable({ providedIn: 'root' })
export class AdminCertificatesApi {
  private readonly http = inject(HttpClient);

  history(code: string, cursor: string | null = null) {
    let params = new HttpParams().set('certificateCode', code);

    if (cursor !== null) {
      params = params.set('cursor', cursor);
    }

    return this.http.get<CertificateHistoryPage>('/api/backoffice/certificates/history', {
      params,
    });
  }

  issue(request: CertificateIssueRequest) {
    return this.http.post<CertificateState>('/api/backoffice/certificates/issue', request);
  }
}
