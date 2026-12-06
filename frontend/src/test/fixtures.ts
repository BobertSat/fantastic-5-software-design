import type { DashboardView, LoginResult, UserProfile } from '../api/types';

export const loginResult: LoginResult = {
  token: 'test-token',
  expiresAt: new Date(Date.now() + 60 * 60 * 1000).toISOString(),
  userId: '11111111-1111-1111-1111-111111111111',
  kycStatus: 'Verified',
};

export const profile: UserProfile = {
  id: loginResult.userId,
  email: 'ona@example.test',
  fullName: 'Ona Testaitė',
  legalType: 'Local',
  kycStatus: 'Verified',
  country: 'LT',
  twoFactorEnabled: true,
};

export const dashboard: DashboardView = {
  generatedAt: '2026-12-06T10:00:00Z',
  accounts: {
    totals: [{ currency: 'EUR', balance: 1250.5, availableBalance: 1200 }],
    accounts: [
      { id: 'a1', iban: 'LT121000011101001000', currency: 'EUR', type: 'Current', balance: 1000.5, availableBalance: 950, status: 'Active' },
      { id: 'a2', iban: 'LT601010012345678901', currency: 'EUR', type: 'Savings', balance: 250, availableBalance: 250, status: 'Blocked' },
    ],
  },
  investments: {
    valueEur: 110,
    investedEur: 100,
    profitEur: 10,
    profitPercent: 10,
    pricesComplete: true,
    roundUpsEnabled: true,
    allocations: [
      { asset: 'VWCE', name: 'Vanguard FTSE All-World', valueEur: 77, percent: 70 },
      { asset: 'BTC', name: 'Bitcoin', valueEur: null, percent: null },
    ],
    history: [
      { date: '2026-11-01', valueEur: 50, investedEur: 50 },
      { date: '2026-12-01', valueEur: 110, investedEur: 100 },
    ],
    yieldEstimate: { annualPercent: 12.5, projectedValueEur: 123.75, basedOnDays: 35, from: '2026-11-01', to: '2026-12-06' },
  },
  unavailable: [],
};
