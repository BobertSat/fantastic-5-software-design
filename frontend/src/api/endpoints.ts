import { apiDownload, apiRequest } from './client';
import type {
  AccountView,
  AssetView,
  CardPaymentReceipt,
  CardPaymentRequest,
  CardView,
  ChangeCardLimitRequest,
  ChangeCardPinRequest,
  BuyRequest,
  DashboardView,
  IssueCardRequest,
  IssuedCard,
  KycDocumentKind,
  KycDocumentView,
  LoginRequest,
  LoginResult,
  OrderView,
  PerformanceView,
  PortfolioView,
  RegisterRequest,
  RegistrationResult,
  RoundUpSettingsView,
  RoundUpView,
  SellRequest,
  TwoFactorSetup,
  TransactionView,
  TransferRequest,
  TransferResult,
  TwoFactorStatus,
  UpdateRoundUpSettings,
  UserProfile,
} from './types';

export const login = (request: LoginRequest) => apiRequest<LoginResult>('POST', '/api/auth/login', request);

export const register = (request: RegisterRequest) => apiRequest<RegistrationResult>('POST', '/api/users/register', request);

export const beginTwoFactorSetup = () => apiRequest<TwoFactorSetup>('POST', '/api/auth/2fa/setup');

export const confirmTwoFactorSetup = (code: string) => apiRequest<TwoFactorStatus>('POST', '/api/auth/2fa/confirm', { code });

export const getProfile = () => apiRequest<UserProfile>('GET', '/api/users/me');

export const getDocuments = () => apiRequest<KycDocumentView[]>('GET', '/api/users/me/documents');

export function uploadDocument(kind: KycDocumentKind, file: File) {
  const form = new FormData();
  form.append('kind', kind);
  form.append('file', file);
  return apiRequest<KycDocumentView>('POST', '/api/users/me/documents', form);
}

export const getDashboard = () => apiRequest<DashboardView>('GET', '/api/dashboard');

// GET/POST /api/accounts return EuroGlobe.Contracts AccountSummary, which has the AccountView fields (plus ownerId).
export const getAccounts = () => apiRequest<AccountView[]>('GET', '/api/accounts');

export const openAccount = (currency: string) => apiRequest<AccountView>('POST', '/api/accounts', { currency });

export const getAccount = (id: string) => apiRequest<AccountView>('GET', `/api/accounts/${id}`);

// The latest 50 entries, newest first.
export const getTransactions = (id: string) =>
  apiRequest<TransactionView[]>('GET', `/api/accounts/${id}/transactions?take=50&newestFirst=true`);

export const sendTransfer = (accountId: string, request: TransferRequest) =>
  apiRequest<TransferResult>('POST', `/api/accounts/${accountId}/transfers`, request);

export const getCards = () => apiRequest<CardView[]>('GET', '/api/cards');

export const payByCard = (cardId: string, request: CardPaymentRequest) =>
  apiRequest<CardPaymentReceipt>('POST', `/api/cards/${cardId}/payments`, request);

// SCR-21 card management (ADR-S006).
export const issueCard = (request: IssueCardRequest) => apiRequest<IssuedCard>('POST', '/api/cards', request);

export const freezeCard = (cardId: string) => apiRequest<CardView>('POST', `/api/cards/${cardId}/freeze`);

export const unfreezeCard = (cardId: string) => apiRequest<CardView>('POST', `/api/cards/${cardId}/unfreeze`);

export const cancelCard = (cardId: string) => apiRequest<CardView>('POST', `/api/cards/${cardId}/cancel`);

export const changeCardLimit = (cardId: string, request: ChangeCardLimitRequest) =>
  apiRequest<CardView>('PUT', `/api/cards/${cardId}/limit`, request);

export const changeCardPin = (cardId: string, request: ChangeCardPinRequest) =>
  apiRequest<void>('POST', `/api/cards/${cardId}/pin`, request);

export const getAssets = () => apiRequest<AssetView[]>('GET', '/api/investments/assets');

export const getPortfolio = () => apiRequest<PortfolioView>('GET', '/api/investments/portfolio');

export const getPerformance = (days = 30) => apiRequest<PerformanceView>('GET', `/api/investments/performance?days=${days}`);

export const getOrders = (take = 10) => apiRequest<OrderView[]>('GET', `/api/investments/orders?take=${take}`);

export const buyInvestment = (request: BuyRequest) => apiRequest<OrderView>('POST', '/api/investments/orders', request);

export const sellInvestment = (request: SellRequest) => apiRequest<OrderView>('POST', '/api/investments/sales', request);

export const getRoundUpSettings = () => apiRequest<RoundUpSettingsView>('GET', '/api/investments/round-up-settings');

export const saveRoundUpSettings = (settings: UpdateRoundUpSettings) =>
  apiRequest<RoundUpSettingsView>('PUT', '/api/investments/round-up-settings', settings);

export const getRoundUps = (take = 20) => apiRequest<RoundUpView[]>('GET', `/api/investments/round-ups?take=${take}`);

/** SCR-24 tax statement: every buy and sale of the year (UTC) as a CSV file (ADR-I011). */
export const downloadStatement = (year: number) =>
  apiDownload(`/api/investments/statement?year=${year}`, `euroglobe-investments-${year}.csv`);
