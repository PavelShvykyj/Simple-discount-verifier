const MAX_BATCH = 99;
const MIN_VISIBLE_NUMBER = 1000;
const MAX_VISIBLE_NUMBER = 999999;

export interface CertificateCodeParts {
  readonly batch: string;
  readonly number: string;
  readonly code: string;
}

export function createCertificateCode(batchText: string, numberText: string): string | null {
  if (!/^\d{1,2}$/.test(batchText) || !/^\d{4,6}$/.test(numberText)) {
    return null;
  }

  const batch = Number(batchText);
  const number = Number(numberText);
  if (batch < 1 || batch > MAX_BATCH || number < MIN_VISIBLE_NUMBER || number > MAX_VISIBLE_NUMBER) {
    return null;
  }

  const batchDigits = String(batch);
  const paddedNumber = String(number).padStart(6, '0');
  const checkDigit = calculateLuhnCheckDigit(batchDigits + paddedNumber);

  return `GC${batchDigits}-${paddedNumber}${checkDigit}`;
}

export function parseCertificateCode(code: string): CertificateCodeParts | null {
  const match = /^GC([1-9]\d*)-(\d{6})(\d)$/.exec(code);
  if (match === null) {
    return null;
  }

  const [, batch, paddedNumber, checkDigit] = match;
  if (!isValidLuhn(batch + paddedNumber + checkDigit)) {
    return null;
  }

  return {
    batch,
    number: paddedNumber,
    code,
  };
}

export function parseScannableCertificateCode(code: string): CertificateCodeParts | null {
  const parts = parseCertificateCode(code);
  if (
    parts === null ||
    parts.batch.length > 2
  ) {
    return null;
  }

  const batch = parts.batch.padStart(2, '0');
  const number = parts.number.padStart(6, '0');

  return createCertificateCode(batch, number) === code
    ? { ...parts, batch, number }
    : null;
}

export function createVisibleCertificateCode(batchText: string, numberText: string): string | null {
  if (!/^\d{2}$/.test(batchText) || !/^\d{4,6}$/.test(numberText)) {
    return null;
  }

  return createCertificateCode(batchText, numberText) === null
    ? null
    : `${Number(batchText)}-${Number(numberText)}`;
}

export function parseVisibleCertificateCode(code: string): CertificateCodeParts | null {
  const match = /^(\d{1,2})-(\d{4,6})$/.exec(code);
  if (match === null) {
    return null;
  }

  const [, batch, number] = match;
  const fullCode = createCertificateCode(batch, number);
  return fullCode === null
    ? null
    : { batch: batch.padStart(2, '0'), number: number.padStart(6, '0'), code: fullCode };
}

function calculateLuhnCheckDigit(digits: string): number {
  let sum = 0;
  let shouldDouble = true;

  for (let index = digits.length - 1; index >= 0; index--) {
    let digit = Number(digits[index]);
    if (shouldDouble) {
      digit *= 2;
      if (digit > 9) {
        digit -= 9;
      }
    }

    sum += digit;
    shouldDouble = !shouldDouble;
  }

  return (10 - (sum % 10)) % 10;
}

function isValidLuhn(digits: string): boolean {
  let sum = 0;
  let shouldDouble = false;

  for (let index = digits.length - 1; index >= 0; index--) {
    let digit = Number(digits[index]);
    if (shouldDouble) {
      digit *= 2;
      if (digit > 9) {
        digit -= 9;
      }
    }

    sum += digit;
    shouldDouble = !shouldDouble;
  }

  return sum % 10 === 0;
}
