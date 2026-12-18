import { CertificateState } from '../../../entities/certificate/model/certificate.types';
import {
  describeCertificateDetails,
  describeCertificateHistory,
} from './certificate-history-entries';

const certificate = {
  code: 'ST0000015',
  nominal: '500.00',
  stateVersion: '9999999999999999996',
  effectiveAtUtc: '2026-12-17T12:00:00Z',
};
const record: CertificateState = {
  ...certificate,
  state: 'WithWaiter',
  waiterName: 'Юлія Гнатюк',
  waiterCode: 'W4',
};
const policy = { WithWaiter: ['AtBranch'] } as const;

describe('describeCertificateHistory', () => {
  it('flags the newer record when an adjacent older record arrives on the next page', () => {
    const firstPage = [record];
    const secondPage = [{ ...record, stateVersion: '9999999999999999997' }];

    expect(describeCertificateHistory(firstPage, policy)[0].disallowedFrom).toBeUndefined();
    const [entry] = describeCertificateHistory([...firstPage, ...secondPage], policy);
    expect(entry.disallowedFrom).toBe('WithWaiter');
    expect(entry.details).toEqual(['Юлія Гнатюк (W4)']);
  });

  it('does not infer a transition across a version gap or when policy is unavailable', () => {
    const adjacent = { ...record, stateVersion: '9999999999999999997' };
    const gap = { ...record, stateVersion: '9999999999999999998' };

    const [afterGap] = describeCertificateHistory([record, gap], policy);
    expect(afterGap.disallowedFrom).toBeUndefined();
    expect(afterGap.title).toBe('У офіціанта');
    expect(describeCertificateHistory([record, adjacent], null)[0].disallowedFrom).toBeUndefined();
    expect(describeCertificateHistory([record, adjacent], {})[0].disallowedFrom).toBe('WithWaiter');
  });

  it('describes a confirmed return and keeps a branch code when its name is absent', () => {
    const [entry] = describeCertificateHistory(
      [
        { ...certificate, state: 'AtBranch', branchCode: 'F05' },
        { ...record, stateVersion: '9999999999999999997' },
      ],
      policy,
    );

    expect(entry.title).toBe('Повернено на філію');
    expect(entry.details).toEqual(['F05']);
    expect(entry.disallowedFrom).toBeUndefined();
  });
});

describe('describeCertificateDetails', () => {
  it('groups the waiter and branch together and puts the receipt on its own line', () => {
    expect(
      describeCertificateDetails({
        ...record,
        branchName: 'Позняки',
        branchCode: 'F03',
        receiptNumber: '0001205',
      }),
    ).toEqual(['Юлія Гнатюк (W4) • Позняки (F03)', 'Чек № 0001205']);
  });

  it('joins the customer details and omits missing values', () => {
    const customer = { ...certificate, state: 'WithCustomer', customerName: 'Олена' } as const;

    expect(describeCertificateDetails({ ...customer, customerPhone: '+380000000000' })).toEqual([
      'Олена • +380000000000',
    ]);
    expect(describeCertificateDetails(customer)).toEqual(['Олена']);
    expect(describeCertificateDetails({ ...certificate, state: 'AtBranch' })).toEqual([]);
  });
});
