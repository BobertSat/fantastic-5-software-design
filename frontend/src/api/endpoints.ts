import { apiRequest } from './client';
import type {
  AssetView,
  BuyRequest,
  DashboardView,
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
