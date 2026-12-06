import { apiRequest } from './client';
import type {
  DashboardView,
  LoginRequest,
  LoginResult,
  RegisterRequest,
  RegistrationResult,
  TwoFactorSetup,
  TwoFactorStatus,
  UserProfile,
} from './types';

export const login = (request: LoginRequest) => apiRequest<LoginResult>('POST', '/api/auth/login', request);

export const register = (request: RegisterRequest) => apiRequest<RegistrationResult>('POST', '/api/users/register', request);

export const beginTwoFactorSetup = () => apiRequest<TwoFactorSetup>('POST', '/api/auth/2fa/setup');

export const confirmTwoFactorSetup = (code: string) => apiRequest<TwoFactorStatus>('POST', '/api/auth/2fa/confirm', { code });

export const getProfile = () => apiRequest<UserProfile>('GET', '/api/users/me');

export const getDashboard = () => apiRequest<DashboardView>('GET', '/api/dashboard');
