import { Injectable } from '@angular/core';

export interface CertificateIssuanceDraft {
  readonly certificate: {
    readonly batch: string;
    readonly number: string;
  };
  readonly phone: string;
  readonly answers: Readonly<Record<string, string>>;
}

@Injectable({ providedIn: 'root' })
export class CertificateIssuanceDraftService {
  private draft: CertificateIssuanceDraft | null = null;

  get(): CertificateIssuanceDraft | null {
    return this.draft;
  }

  save(draft: CertificateIssuanceDraft): void {
    this.draft = draft;
  }
}
