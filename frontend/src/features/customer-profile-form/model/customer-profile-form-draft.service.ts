import { Injectable } from '@angular/core';

export interface CustomerProfileFormDraft {
  readonly phone: string;
  readonly physicalCardNumber: string;
  readonly answers: Readonly<Record<string, string>>;
  readonly activationCodeCandidate: string | null;
  readonly activationCode: string;
  readonly isActivationCodeSent: boolean;
}

@Injectable({ providedIn: 'root' })
export class CustomerProfileFormDraftService {
  private draft: CustomerProfileFormDraft | null = null;

  get(): CustomerProfileFormDraft | null {
    return this.draft;
  }

  save(draft: CustomerProfileFormDraft): void {
    this.draft = draft;
  }

  clear(): void {
    this.draft = null;
  }
}
