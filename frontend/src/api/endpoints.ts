import { apiRequest } from './client';
import type {
  AccountView,
  AssetView,
  CardPaymentReceipt,
  CardPaymentRequest,
  CardView,
  BuyRequest,
  DashboardView,
  LoginRequest,
  LoginResult,
  OrderView,
  PerformanceView,
  PortfolioView,
  RegisterRequest,
  RegistrationResult,
  RoundUpSettingsView,
  RoundUpView,
  TwoFactorSetup,
  TransactionView,
  TwoFactorStatus,
  UpdateRoundUpSettings,
  UserProfile,
} from './types';

export const login = (request: LoginRequest) => apiRequest<LoginResult>('POST', '/api/auth/login', request);

export const register = (request: RegisterRequest) => apiRequest<RegistrationResult>('POST', '/api/users/register', request);

export const beginTwoFactorSetup = () => apiRequest<TwoFactorSetup>('POST', '/api/auth/2fa/setup');

export const confirmTwoFactorSetup = (code: string) => apiRequest<TwoFactorStatus>('POST', '/api/auth/2fa/confirm', { code });

export const getProfile = () => apiRequest<UserProfile>('GET', '/api/users/me');

export const getDashboard = () => apiRequest<DashboardView>('GET', '/api/dashboard');

// GET/POST /api/accounts return EuroGlobe.Contracts AccountSummary, which has the AccountView fields (plus ownerId).
export const getAccounts = () => apiRequest<AccountView[]>('GET', '/api/accounts');

export const openAccount = (currency: string) => apiRequest<AccountView>('POST', '/api/accounts', { currency });

export const getAccount = (id: string) => apiRequest<AccountView>('GET', `/api/accounts/${id}`);

// The first 50 entries (the API lists them oldest first, 50 by default).
export const getTransactions = (id: string) => apiRequest<TransactionView[]>('GET', `/api/accounts/${id}/transactions`);

export const getCards = () => apiRequest<CardView[]>('GET', '/api/cards');

export const payByCard = (cardId: string, request: CardPaymentRequest) =>
  apiRequest<CardPaymentReceipt>('POST', `/api/cards/${cardId}/payments`, request);

export const getAssets = () => apiRequest<AssetView[]>('GET', '/api/investments/assets');

export const getPortfolio = () => apiRequest<PortfolioView>('GET', '/api/investments/portfolio');

export const getPerformance = (days = 30) => apiRequest<PerformanceView>('GET', `/api/investments/performance?days=${days}`);

export const getOrders = (take = 10) => apiRequest<OrderView[]>('GET', `/api/investments/orders?take=${take}`);

export const buyInvestment = (request: BuyRequest) => apiRequest<OrderView>('POST', '/api/investments/orders', request);

export const getRoundUpSettings = () => apiRequest<RoundUpSettingsView>('GET', '/api/investments/round-up-settings');

export const saveRoundUpSettings = (settings: UpdateRoundUpSettings) =>
  apiRequest<RoundUpSettingsView>('PUT', '/api/investments/round-up-settings', settings);

export const getRoundUps = (take = 20) => apiRequest<RoundUpView[]>('GET', `/api/investments/round-ups?take=${take}`);
