import type { AssetView, DashboardView, LoginResult, OrderView, PerformanceView, PortfolioView, RoundUpSettingsView, UserProfile } from '../api/types';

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
    roundUpsInvestedEur: 42.3,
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
  leasing: [{ contractId: 'l1', vehicleModel: 'Audi Q4 e-tron', state: 'Active', monthlyFee: 429, nextBillingDate: '2026-12-28' }],
  vaults: [
    { vaultId: 'v1', name: 'Flat Vilnius Vault', status: 'Active', balance: 1230, availableBalance: 1100, pendingWithdrawals: 3, awaitingMyVote: 2 },
    { vaultId: 'v2', name: 'Trip', status: 'Forming', balance: null, availableBalance: null, pendingWithdrawals: 0, awaitingMyVote: 0 },
  ],
  eurUsd: { base: 'EUR', quote: 'USD', rate: 1.0842, asOf: '2026-12-06T09:00:00Z', isStale: false },
  notifications: 2,
  unavailable: [],
};

export const assets: AssetView[] = [
  { symbol: 'BTC', name: 'Bitcoin', type: 'Crypto', price: { priceEur: 80000, asOf: '2026-12-06T10:00:00Z', source: 'test', isStale: false } },
  { symbol: 'SPY', name: 'S&P 500 ETF', type: 'Etf', price: { priceEur: 500, asOf: '2026-12-06T10:00:00Z', source: 'test', isStale: true } },
];

export const portfolio: PortfolioView = {
  investedEur: 100,
  valueEur: 90,
  profitEur: -10,
  profitPercent: -10,
  pricesComplete: false,
  roundUpsInvestedEur: 12.4,
  holdings: [
    {
      asset: 'BTC',
      name: 'Bitcoin',
      units: 0.00112345,
      investedEur: 60,
      averageBuyPriceEur: 53406.0,
      price: assets[0].price,
      valueEur: 90,
      profitEur: 30,
      profitPercent: 50,
      allocationPercent: 100,
    },
    {
      asset: 'SPY',
      name: 'S&P 500 ETF',
      units: 0.08,
      investedEur: 40,
      averageBuyPriceEur: 500,
      price: { ...assets[1].price!, isStale: true },
      valueEur: null,
      profitEur: null,
      profitPercent: null,
      allocationPercent: null,
    },
  ],
};

export const performance: PerformanceView = {
  from: '2026-11-06',
  to: '2026-12-06',
  gainEur: 5,
  gainPercent: 5.5,
  points: [
    { date: '2026-11-06', valueEur: 80, investedEur: 80 },
    { date: '2026-12-06', valueEur: 90, investedEur: 100 },
  ],
};

export const orders: OrderView[] = [
  { id: 'o1', asset: 'BTC', side: 'Buy', amountEur: 10, priceEur: 80000, units: 0.000125, source: 'Manual', executedAt: '2026-12-05T09:30:00Z' },
  { id: 'o2', asset: 'SPY', side: 'Buy', amountEur: 1.2, priceEur: 500, units: 0.0024, source: 'RoundUp', executedAt: '2026-12-04T18:00:00Z' },
];

export const roundUpSettings: RoundUpSettingsView = {
  enabled: false,
  multiplier: 1,
  minMultiplier: 1,
  maxMultiplier: 3,
  allocations: [{ asset: 'BTC', percent: 100 }],
};
