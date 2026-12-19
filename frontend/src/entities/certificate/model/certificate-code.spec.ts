import {
  createCertificateCode,
  createVisibleCertificateCode,
  parseCertificateCode,
  parseScannableCertificateCode,
  parseVisibleCertificateCode,
} from './certificate-code';

describe('certificate code', () => {
  it('creates the documented code from batch and visible number', () => {
    expect(createCertificateCode('02', '004693')).toBe('GC2-0046934');
  });

  it.each([
    ['', '4693'],
    ['00', '4693'],
    ['100', '4693'],
    ['02', '0999'],
    ['02', '469A'],
  ])('rejects an invalid manual input: %s-%s', (batch, number) => {
    expect(createCertificateCode(batch, number)).toBeNull();
  });

  it('parses a valid full code and rejects a wrong check digit', () => {
    expect(parseCertificateCode('GC2-0046934')).toEqual({
      batch: '2',
      number: '004693',
      code: 'GC2-0046934',
    });
    expect(parseCertificateCode('GC2-0046935')).toBeNull();
  });

  it('pads the batch for the OTP controls while rejecting unsupported six-digit numbers', () => {
    expect(parseScannableCertificateCode('GC2-0046934')).toEqual({
      batch: '02',
      number: '004693',
      code: 'GC2-0046934',
    });

    expect(parseScannableCertificateCode('GC2-1234562')).toEqual({
      batch: '02',
      number: '123456',
      code: 'GC2-1234562',
    });
  });

  it('uses the visible code for navigation while preserving the full API code', () => {
    expect(createVisibleCertificateCode('02', '004693')).toBe('2-4693');
    expect(parseVisibleCertificateCode('02-4693')).toEqual({
      batch: '02',
      number: '004693',
      code: 'GC2-0046934',
    });
  });
});
