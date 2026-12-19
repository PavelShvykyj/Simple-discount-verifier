export type CertificateStatus = 'AtBranch' | 'WithCustomer' | 'WithWaiter';
export type CertificateAllowedTransitions = Readonly<
  Partial<Record<CertificateStatus, readonly CertificateStatus[]>>
>;

export interface CertificateState {
  readonly code: string;
  readonly nominal: string;
  readonly stateVersion: string;
  readonly effectiveAtUtc: string;
  readonly state: CertificateStatus;
  readonly branchCode?: string;
  readonly branchName?: string;
  readonly customerPhone?: string;
  readonly customerName?: string;
  readonly waiterCode?: string;
  readonly waiterName?: string;
  readonly receiptNumber?: string;
  readonly answers?: readonly CertificateAnswer[];
}

export interface CertificateHistoryPage {
  readonly current: CertificateState;
  readonly items: readonly CertificateState[];
  readonly nextCursor: string | null;
  readonly allowedTransitions?: CertificateAllowedTransitions | null;
}

export interface CertificateAnswer {
  readonly code: string;
  readonly value: string | null;
}

export interface CertificateIssueRequest {
  readonly code: string;
  readonly expectedStateVersion: string;
  readonly customerPhone: string;
  readonly customerName: string;
  readonly answers: readonly CertificateAnswer[];
}
