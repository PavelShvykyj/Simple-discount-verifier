import { Pipe, PipeTransform } from '@angular/core';

import { parseCertificateCode } from '../model/certificate-code';

@Pipe({
  name: 'certificateVisibleCode',
  standalone: true,
})
export class CertificateVisibleCodePipe implements PipeTransform {
  transform(code: string): string {
    const parts = parseCertificateCode(code);
    return parts === null
      ? code
      : `${parts.batch.padStart(2, '0')} • ${Number(parts.number)}`;
  }
}
