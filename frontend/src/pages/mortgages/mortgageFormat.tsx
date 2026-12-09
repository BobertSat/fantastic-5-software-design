import type { MortgageState, RateType } from '../../api/mortgages';

const locale = 'en-IE';

/** A rate stored as a fraction, e.g. 0.0415 -> "4.15%". */
export function rate(fraction: number): string {
  return `${(fraction * 100).toFixed(2)}%`;
}

/** A ratio such as DTI or LTV, e.g. 0.2755 -> "27.6%". */
export function ratio(fraction: number): string {
  return `${(fraction * 100).toFixed(1)}%`;
}

/** "yyyy-MM-dd" from the API (a date without time) -> "28 Dec 2026", independent of the browser's time zone. */
export function day(isoDate: string): string {
  const [y, m, d] = isoDate.split('-').map(Number);
  return new Intl.DateTimeFormat(locale, { dateStyle: 'medium', timeZone: 'UTC' }).format(new Date(Date.UTC(y, m - 1, d)));
}

/** 300 -> "25 years", 277 -> "23 years 1 month". */
export function term(months: number): string {
  const years = Math.floor(months / 12);
  const rest = months % 12;
  const parts = [];
  if (years > 0) {
    parts.push(`${years} ${years === 1 ? 'year' : 'years'}`);
  }
  if (rest > 0 || years === 0) {
    parts.push(`${rest} ${rest === 1 ? 'month' : 'months'}`);
  }
  return parts.join(' ');
}

export function rateLabel(type: RateType): string {
  return type === 'Fixed' ? 'Fixed' : 'Variable (Euribor + margin)';
}

const stateLabels: Record<MortgageState, string> = {
  UnderReview: 'Under review',
  Approved: 'Approved',
  Rejected: 'Rejected',
  Active: 'Active',
  Delinquent: 'Payment overdue',
  Closed: 'Closed',
};

export function StateBadge({ state }: { state: MortgageState }) {
  return <span className={`state state-${state.toLowerCase()}`}>{stateLabels[state]}</span>;
}

/** Parses "12 500,50" or "12500.5" typed by a person; NaN when it isn't a number. */
export function parseAmount(text: string): number {
  const cleaned = text.replace(/\s/g, '').replace(',', '.');
  return cleaned === '' ? Number.NaN : Number(cleaned);
}
