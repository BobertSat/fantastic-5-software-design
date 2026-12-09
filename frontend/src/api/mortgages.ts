// Smart Mortgage API (SCR-06 to SCR-10). Types mirror EuroGlobe.Mortgages.Application DTOs; enums are their names,
// money is EUR, rates are fractions (0.0415 = 4.15 %), dates without time are "yyyy-MM-dd".
// Kept apart from types.ts/endpoints.ts so mortgage screens don't conflict with other modules' changes.
import { apiRequest } from './client';
import type { AccountView } from './types';

export type MortgageState = 'UnderReview' | 'Approved' | 'Rejected' | 'Active' | 'Delinquent' | 'Closed';
export type RateType = 'Fixed' | 'Variable';
export type ClosureReason = 'Repaid' | 'Terminated';
export type InstallmentStatus = 'Scheduled' | 'Paid' | 'Overdue';
export type EarlyRepaymentMode = 'ReduceTerm' | 'ReducePayment';
export type MortgagePurpose = 'Primary' | 'BuyToLet';

// QuoteRequest / MortgageQuote / RateOptionQuote
export interface RateOptionQuote {
  rateType: RateType;
  annualRate: number;
  euribor: number | null;
  margin: number | null;
  monthlyPayment: number;
  totalInterest: number;
  totalCost: number;
}

export interface MortgageQuote {
  amount: number;
  termMonths: number;
  options: RateOptionQuote[];
}

// ApplyForMortgageRequest (ADR-M007)
export interface ApplyForMortgageRequest {
  propertyValue: number;
  downPayment: number;
  amount: number;
  termMonths: number;
  purpose: MortgagePurpose;
  netMonthlyIncome: number;
  existingMonthlyDebt: number;
  accountId: string;
  incomeProofDocumentRef: string;
  creditCheckConsent: boolean;
}

// ScoringRuleView: CreditBureau (score vs minimum), DTI, LTV, StressTest (fractions; StressTest is informational)
export interface ScoringRuleView {
  name: string;
  value: number;
  limit: number;
  passed: boolean;
  informational: boolean;
}

export interface ScoringResult {
  approved: boolean;
  creditScore: number | null;
  ltvRatio: number | null;
  dtiRatio: number | null;
  stressDtiRatio: number | null;
  rules: ScoringRuleView[];
  rejectionReasons: string[];
}

// MortgageDetails
export interface MortgageDetails {
  id: string;
  state: MortgageState;
  closureReason: ClosureReason | null;
  accountId: string;
  propertyValue: number;
  downPayment: number;
  amount: number;
  termMonths: number;
  purpose: MortgagePurpose;
  netMonthlyIncome: number;
  existingMonthlyDebt: number;
  rejectionReasons: string[];
  rateType: RateType | null;
  annualRate: number | null;
  margin: number | null;
  monthlyPayment: number | null;
  remainingPrincipal: number;
  remainingTermMonths: number;
  nextDueDate: string | null;
  signedAt: string | null;
  disbursedAt: string | null;
  isSubscribedToEuribor: boolean;
  delinquentSince: string | null;
  closedAt: string | null;
  createdAt: string;
  updatedAt: string;
  scoring: ScoringResult | null;
}

// MortgageListItem
export interface MortgageListItem {
  id: string;
  state: MortgageState;
  amount: number;
  termMonths: number;
  rateType: RateType | null;
  annualRate: number | null;
  monthlyPayment: number | null;
  remainingPrincipal: number;
  nextDueDate: string | null;
  createdAt: string;
}

// StateTransitionView
export interface StateTransitionView {
  from: MortgageState | null;
  to: MortgageState;
  reason: string | null;
  at: string;
  actor: string;
}

// RateDecisionResult
export interface RateDecisionResult {
  mortgageId: string;
  state: MortgageState;
  rateType: RateType;
  annualRate: number;
  euribor: number | null;
  margin: number | null;
  monthlyPayment: number;
  totalInterest: number;
  totalCost: number;
}

// InstallmentView
export interface InstallmentView {
  seq: number;
  dueDate: string;
  principalPart: number;
  interestPart: number;
  amount: number;
  status: InstallmentStatus;
  paidAt: string | null;
  paidAmount: number | null;
}

// PaymentResult (ADR-M009)
export interface PaymentResult {
  installmentsPaid: number;
  amountPaid: number;
  state: MortgageState;
  closureReason: ClosureReason | null;
  remainingPrincipal: number;
  nextDueDate: string | null;
}

// EarlyRepaymentPreview / EarlyRepaymentOption / EarlyRepaymentResult (ADR-M021)
export interface EarlyRepaymentOption {
  mode: EarlyRepaymentMode;
  newMonthlyPayment: number;
  newRemainingTermMonths: number;
  newLastDueDate: string | null;
  interestSaved: number;
}

export interface EarlyRepaymentPreview {
  mortgageId: string;
  amount: number;
  remainingPrincipal: number;
  remainingPrincipalAfter: number;
  currentMonthlyPayment: number;
  currentRemainingTermMonths: number;
  currentLastDueDate: string | null;
  fullRepayment: boolean;
  reduceTerm: EarlyRepaymentOption;
  reducePayment: EarlyRepaymentOption | null;
}

export interface EarlyRepaymentResult {
  mortgageId: string;
  amount: number;
  mode: EarlyRepaymentMode;
  state: MortgageState;
  closureReason: ClosureReason | null;
  remainingPrincipal: number;
  monthlyPayment: number;
  remainingTermMonths: number;
  nextDueDate: string | null;
  lastDueDate: string | null;
  interestSaved: number;
}

const base = '/api/mortgages';

export const quoteMortgage = (amount: number, termMonths: number) =>
  apiRequest<MortgageQuote>('POST', `${base}/quote`, { amount, termMonths });

export const applyForMortgage = (request: ApplyForMortgageRequest) => apiRequest<MortgageDetails>('POST', base, request);

export const getMortgages = () => apiRequest<MortgageListItem[]>('GET', base);

export const getMortgage = (id: string) => apiRequest<MortgageDetails>('GET', `${base}/${id}`);

export const getMortgageHistory = (id: string) => apiRequest<StateTransitionView[]>('GET', `${base}/${id}/history`);

export const decideRate = (id: string, rateType: RateType) =>
  apiRequest<RateDecisionResult>('POST', `${base}/${id}/rate-decision`, { rateType });

export const signMortgage = (id: string, totpCode: string) => apiRequest<MortgageDetails>('POST', `${base}/${id}/sign`, { totpCode });

export const getSchedule = (id: string) => apiRequest<InstallmentView[]>('GET', `${base}/${id}/schedule`);

export const payDue = (id: string) => apiRequest<PaymentResult>('POST', `${base}/${id}/payments`);

export const previewEarlyRepayment = (id: string, amount: number) =>
  apiRequest<EarlyRepaymentPreview>('GET', `${base}/${id}/amortize/preview?amount=${amount}`);

export const repayEarly = (id: string, amount: number, mode: EarlyRepaymentMode, totpCode: string) =>
  apiRequest<EarlyRepaymentResult>('POST', `${base}/${id}/amortize`, { amount, mode, totpCode });

/** The customer's own accounts (member 2's API); the mortgage needs an active EUR one. */
export const getMyAccounts = () => apiRequest<AccountView[]>('GET', '/api/accounts');
