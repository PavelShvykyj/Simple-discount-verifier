import {
  createCertificateCode,
  createVisibleCertificateCode,
  parseCertificateCode,
  parseScannableCertificateCode,
  parseVisibleCertificateCode,
} from './certificate-code';

describe('certificate code', () => {
  it('creates the documented code from batch and visible number', () => {
    expect(createCertificateCode('2', '4693')).toBe('GC2-0046934');
    expect(createCertificateCode('02', '004693')).toBe('GC2-0046934');
  });

  it.each(['1000', '12345', '999999'])('round-trips the visible number %s', (number) => {
    const code = createCertificateCode('99', number);
    expect(parseScannableCertificateCode(code!)).toEqual({ batch: '99', number, code });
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
      number: '4693',
      code: 'GC2-0046934',
    });
    expect(parseCertificateCode('GC2-0046935')).toBeNull();
  });

  it('returns the same unpadded input values as the printed label when scanning', () => {
    expect(parseScannableCertificateCode('GC2-0046934')).toEqual({
      batch: '2',
      number: '4693',
      code: 'GC2-0046934',
    });

    expect(parseScannableCertificateCode('GC2-1234562')).toEqual({
      batch: '2',
      number: '123456',
      code: 'GC2-1234562',
    });
  });

  it('uses the visible code for navigation while preserving the full API code', () => {
    expect(createVisibleCertificateCode('2', '4693')).toBe('2-4693');
    expect(createVisibleCertificateCode('02', '004693')).toBe('2-4693');
    expect(parseVisibleCertificateCode('02-004693')).toEqual({
      batch: '2',
      number: '4693',
      code: 'GC2-0046934',
    });
  });
});
