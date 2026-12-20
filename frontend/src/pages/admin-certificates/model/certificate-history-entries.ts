import {
  CertificateAllowedTransitions,
  CertificateState,
  CertificateStatus,
} from '../../../entities/certificate/model/certificate.types';

const registrationVersion = '9999999999999999999';
const versionPattern = /^\d{19}$/;

export const certificateStateLabels: Record<CertificateStatus, string> = {
  AtBranch: 'На філії',
  WithCustomer: 'У клієнта',
  WithWaiter: 'У офіціанта',
};

const historyEventLabels: Record<CertificateStatus, string> = {
  AtBranch: 'Повернено на філію',
  WithCustomer: 'Видано клієнту',
  WithWaiter: certificateStateLabels.WithWaiter,
};

function describeSubject(name: string | undefined, code: string | undefined): string | undefined {
  return name && code ? `${name} (${code})` : name || code;
}

export function describeCertificateDetails(entry: CertificateState): string[] {
  const participants = [
    entry.customerName,
    entry.customerPhone,
    describeSubject(entry.waiterName, entry.waiterCode),
    describeSubject(entry.branchName, entry.branchCode),
  ]
    .filter(Boolean)
    .join(' • ');
  const receipt = entry.receiptNumber ? `Чек № ${entry.receiptNumber}` : '';

  return [participants, receipt].filter(Boolean);
}

export function describeCertificateHistory(
  entries: readonly CertificateState[],
  policy: CertificateAllowedTransitions | null,
) {
  return entries.map((entry, index) => {
    const older = entries[index + 1];
    const from =
      older &&
      versionPattern.test(entry.stateVersion) &&
      versionPattern.test(older.stateVersion) &&
      BigInt(older.stateVersion) - BigInt(entry.stateVersion) === 1n
        ? older.state
        : undefined;

    return {
      ...entry,
      title:
        entry.state === 'AtBranch' && entry.stateVersion === registrationVersion
          ? 'Зареєстровано'
          : historyEventLabels[entry.state],
      details: describeCertificateDetails(entry),
      disallowedFrom: from && policy && !policy[from]?.includes(entry.state) ? from : undefined,
    };
  });
}
