import { CertificateVisibleCodePipe } from './certificate-visible-code.pipe';

describe('CertificateVisibleCodePipe', () => {
  const pipe = new CertificateVisibleCodePipe();

  it('formats a generated certificate code for display', () => {
    expect(pipe.transform('GC2-0046934')).toBe('02 • 4693');
  });

  it('keeps legacy codes unchanged', () => {
    expect(pipe.transform('000123')).toBe('000123');
  });
});
