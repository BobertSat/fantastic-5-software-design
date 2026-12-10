import { ApiError, errorMessage } from '../../api/client';
import type { BaseInsurance, LeasingState } from '../../api/leasing';
import type { AccountView } from '../../api/types';

const locale = 'en-IE';

// The API's default choices (LeasingOptions, ADR-L002). It has no endpoint for them; if the configuration ever
// differs, the builder's own field errors say which values are allowed (ADR-L008).
export const TermOptions = [24, 36, 48];
export const KmOptions = [15000, 20000, 30000];

/** 20000 -> "20,000 km". */
export function km(value: number): string {
  return `${new Intl.NumberFormat(locale).format(value)} km`;
}

/** "yyyy-MM-dd" from the API -> "28 Dec 2026", independent of the browser's time zone. */
export function day(isoDate: string): string {
  const [y, m, d] = isoDate.split('-').map(Number);
  return new Intl.DateTimeFormat(locale, { dateStyle: 'medium', timeZone: 'UTC' }).format(new Date(Date.UTC(y, m - 1, d)));
}

export function insuranceLabel(insurance: BaseInsurance): string {
  return insurance === 'FullKasko' ? 'Full Kasko' : 'Franchise';
}

/** The base insurance and any add-ons, e.g. "Full Kasko + extended warranty + travel coverage". */
export function coverLabel(c: { insurance: BaseInsurance; extendedWarranty: boolean; travelCoverage: boolean }): string {
  return [insuranceLabel(c.insurance), c.extendedWarranty && 'extended warranty', c.travelCoverage && 'travel coverage']
    .filter(Boolean)
    .join(' + ');
}

/** Accounts a lease can be paid from: the customer's own active EUR accounts, not a shared vault's (ACCOUNT_NOT_ELIGIBLE). */
export function payingAccounts(accounts: AccountView[]): AccountView[] {
  return accounts.filter((a) => a.currency === 'EUR' && a.status === 'Active' && a.type !== 'Group');
}

/** A typed down payment: 0 or more, up to 2 decimals, dot or comma; otherwise null. */
export function parseDownPayment(text: string): number | null {
  const value = text.trim();
  return /^\d+([.,]\d{1,2})?$/.test(value) ? Number(value.replace(',', '.')) : null;
}

const stateLabels: Record<LeasingState, string> = {
  Draft: 'Quote',
  Active: 'Active',
  Rejected: 'Rejected',
  Closed: 'Closed',
};

export function StateBadge({ state }: { state: LeasingState }) {
  return <span className={`state state-${state.toLowerCase()}`}>{stateLabels[state]}</span>;
}

const messages: Record<string, string> = {
  INVALID_TOTP: 'That code is not valid. Enter the current code from your authenticator app.',
  INSUFFICIENT_FUNDS: "There isn't enough money in the account for the down payment and the first monthly fee.",
  ACCOUNT_NOT_ACTIVE: 'The account to pay from is not active. Choose another account.',
  ACCOUNT_NOT_ELIGIBLE: "A shared vault's account can't pay for a lease. Choose one of your own accounts.",
  ACCOUNT_NOT_OWNED: "That account isn't yours. Choose one of your own accounts.",
  ACCOUNT_CURRENCY: 'Leases are paid in euros. Choose a EUR account.',
  KYC_INCOMPLETE: 'Finish verifying your identity before applying for a lease.',
  PAYMENT_FAILED: 'The payment could not be taken, so nothing was charged. Please try again later.',
  INVALID_LEASING_STATE: 'This quote has already been decided. Reload the page to see the result.',
  VEHICLE_NOT_FOUND: 'That car is no longer in the catalog.',
  LEASING_NOT_FOUND: 'This lease was not found.',
};

/** A customer-facing message for a failed leasing call: known codes get their own text, others the API's message. */
export function leasingError(error: unknown): string {
  return (error instanceof ApiError && error.code && messages[error.code]) || errorMessage(error);
}
