const locale = 'en-IE';

export function money(amount: number, currency: string): string {
  return new Intl.NumberFormat(locale, { style: 'currency', currency }).format(amount);
}

export function percent(value: number): string {
  const sign = value > 0 ? '+' : '';
  return `${sign}${value.toFixed(2)}%`;
}

/** "LT12 1000 0111 0100 1000" style grouping, easier to read and check. */
export function iban(value: string): string {
  return value.replace(/\s+/g, '').replace(/(.{4})/g, '$1 ').trim();
}

/** Asset units, e.g. 0.00012345 BTC: up to 8 decimals, no trailing zeros. */
export function units(value: number): string {
  return new Intl.NumberFormat(locale, { maximumFractionDigits: 8 }).format(value);
}

export const invalidAmount = 'Enter an amount above 0 with at most 2 decimals, e.g. 25.50.';

/** A typed money amount: above 0, up to 2 decimals, dot or comma ("25", "25.5", "25,50"); otherwise null. */
export function parseAmount(text: string): number | null {
  const value = text.trim();
  if (!/^\d+([.,]\d{1,2})?$/.test(value)) {
    return null;
  }
  const amount = Number(value.replace(',', '.'));
  return amount > 0 ? amount : null;
}

export function dateTime(iso: string): string {
  return new Intl.DateTimeFormat(locale, { dateStyle: 'medium', timeStyle: 'short' }).format(new Date(iso));
}
