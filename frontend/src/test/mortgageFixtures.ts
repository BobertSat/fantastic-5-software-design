import type {
  EarlyRepaymentPreview,
  InstallmentView,
  MortgageDetails,
  MortgageListItem,
  MortgageQuote,
  ScoringResult,
  StateTransitionView,
} from '../api/mortgages';
import type { AccountView } from '../api/types';

// Values from the backend's oracle: EUR 200,000 over 300 months, fixed 3.65 %, variable 2.75 % + 1.40 %.

export const mortgageId = 'm-1';

export const eurAccount: AccountView = {
  id: 'acc-eur',
  iban: 'LT121000011101001000',
  currency: 'EUR',
  type: 'Individual',
  balance: 15000,
  availableBalance: 15000,
  status: 'Active',
};

export const quote: MortgageQuote = {
  amount: 200000,
  termMonths: 300,
  options: [
    { rateType: 'Fixed', annualRate: 0.0365, euribor: null, margin: null, monthlyPayment: 1017.41, totalInterest: 105222.16, totalCost: 305222.16 },
    { rateType: 'Variable', annualRate: 0.0415, euribor: 0.0275, margin: 0.014, monthlyPayment: 1072.31, totalInterest: 121692.17, totalCost: 321692.17 },
  ],
};

export const approvedScoring: ScoringResult = {
  approved: true,
  creditScore: 712,
  ltvRatio: 0.8,
  dtiRatio: 0.2755,
  stressDtiRatio: 0.3201,
  rules: [
    { name: 'CreditBureau', value: 712, limit: 600, passed: true, informational: false },
    { name: 'DTI', value: 0.2755, limit: 0.35, passed: true, informational: false },
    { name: 'LTV', value: 0.8, limit: 0.85, passed: true, informational: false },
    { name: 'StressTest', value: 0.3201, limit: 0.35, passed: true, informational: true },
  ],
  rejectionReasons: [],
};

export const approved: MortgageDetails = {
  id: mortgageId,
  state: 'Approved',
  closureReason: null,
  accountId: eurAccount.id,
  propertyValue: 250000,
  downPayment: 50000,
  amount: 200000,
  termMonths: 300,
  purpose: 'Primary',
  netMonthlyIncome: 4800,
  existingMonthlyDebt: 250,
  rejectionReasons: [],
  rateType: null,
  annualRate: null,
  margin: null,
  monthlyPayment: null,
  remainingPrincipal: 200000,
  remainingTermMonths: 300,
  nextDueDate: null,
  signedAt: null,
  disbursedAt: null,
  isSubscribedToEuribor: false,
  delinquentSince: null,
  closedAt: null,
  createdAt: '2026-11-30T09:00:00Z',
  updatedAt: '2026-11-30T09:00:00Z',
  scoring: approvedScoring,
};

export const withVariableRate: MortgageDetails = { ...approved, rateType: 'Variable', annualRate: 0.0415, margin: 0.014, monthlyPayment: 1072.31 };

export const active: MortgageDetails = {
  ...withVariableRate,
  state: 'Active',
  nextDueDate: '2026-12-28',
  signedAt: '2026-11-30T09:05:00Z',
  disbursedAt: '2026-11-30T09:05:00Z',
  isSubscribedToEuribor: true,
};

export const rejected: MortgageDetails = {
  ...approved,
  state: 'Rejected',
  netMonthlyIncome: 2000,
  rejectionReasons: ['Debt-to-income ratio 66.1% is above the 35.0% limit.'],
  scoring: {
    ...approvedScoring,
    approved: false,
    dtiRatio: 0.6612,
    rules: approvedScoring.rules.map((r) => (r.name === 'DTI' ? { ...r, value: 0.6612, passed: false } : r)),
    rejectionReasons: ['Debt-to-income ratio 66.1% is above the 35.0% limit.'],
  },
};

export const schedule: InstallmentView[] = Array.from({ length: 300 }, (_, i) => ({
  seq: i + 1,
  dueDate: `${2026 + Math.floor((11 + i) / 12)}-${String(((11 + i) % 12) + 1).padStart(2, '0')}-28`,
  principalPart: 380.64 + i,
  interestPart: 691.67 - i,
  amount: 1072.31,
  status: 'Scheduled',
  paidAt: null,
  paidAmount: null,
}));

export const preview: EarlyRepaymentPreview = {
  mortgageId,
  amount: 10000,
  remainingPrincipal: 200000,
  remainingPrincipalAfter: 190000,
  currentMonthlyPayment: 1072.31,
  currentRemainingTermMonths: 300,
  currentLastDueDate: '2051-11-28',
  fullRepayment: false,
  reduceTerm: { mode: 'ReduceTerm', newMonthlyPayment: 1071.87, newRemainingTermMonths: 275, newLastDueDate: '2049-10-28', interestSaved: 16929.55 },
  reducePayment: { mode: 'ReducePayment', newMonthlyPayment: 1018.69, newRemainingTermMonths: 300, newLastDueDate: '2051-11-28', interestSaved: 6083.49 },
};

export const history: StateTransitionView[] = [
  { from: null, to: 'UnderReview', reason: 'Application submitted', at: '2026-11-30T09:00:00Z', actor: 'user:x' },
  { from: 'UnderReview', to: 'Approved', reason: 'All credit checks passed', at: '2026-11-30T09:00:00Z', actor: 'system' },
];

export function listItem(m: MortgageDetails): MortgageListItem {
  return {
    id: m.id,
    state: m.state,
    amount: m.amount,
    termMonths: m.termMonths,
    rateType: m.rateType,
    annualRate: m.annualRate,
    monthlyPayment: m.monthlyPayment,
    remainingPrincipal: m.remainingPrincipal,
    nextDueDate: m.nextDueDate,
    createdAt: m.createdAt,
  };
}
