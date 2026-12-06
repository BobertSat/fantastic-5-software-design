// Mirrors of the API's JSON (enums are sent as strings). Keep in sync with the C# records named in each comment.

export type KycStatus = 'Pending' | 'Verified' | 'Rejected';

// EuroGlobe.Identity.Application.LoginRequest / LoginResult
export interface LoginRequest {
  email: string;
  password: string;
  totpCode?: string;
}

export interface LoginResult {
  token: string;
  expiresAt: string;
  userId: string;
  kycStatus: KycStatus;
}

// EuroGlobe.Identity.Application.UserProfile
export interface UserProfile {
  id: string;
  email: string;
  fullName: string;
  legalType: 'Local' | 'Foreign' | 'Business';
  kycStatus: KycStatus;
  country: string;
  twoFactorEnabled: boolean;
}

// EuroGlobe.Dashboard.DashboardView (ADR-D001)
export interface DashboardView {
  generatedAt: string;
  accounts: AccountsSection | null;
  investments: InvestmentsSection | null;
  unavailable: string[];
}

export interface AccountsSection {
  totals: CurrencyTotal[];
  accounts: AccountView[];
}

export interface CurrencyTotal {
  currency: string;
  balance: number;
  availableBalance: number;
}

export interface AccountView {
  id: string;
  iban: string;
  currency: string;
  type: string;
  balance: number;
  availableBalance: number;
  status: string;
}

export interface InvestmentsSection {
  valueEur: number;
  investedEur: number;
  profitEur: number;
  profitPercent: number;
  pricesComplete: boolean;
  roundUpsEnabled: boolean;
  allocations: AllocationView[];
  history: HistoryPoint[];
  yieldEstimate: YieldEstimate | null;
}

export interface AllocationView {
  asset: string;
  name: string;
  valueEur: number | null;
  percent: number | null;
}

export interface HistoryPoint {
  date: string;
  valueEur: number;
  investedEur: number;
}

export interface YieldEstimate {
  annualPercent: number;
  projectedValueEur: number;
  basedOnDays: number;
  from: string;
  to: string;
}

// EuroGlobe.Identity.Application.RegisterRequest (spec §9.3, SCR-01A/B/C, ADR-S003)
export type LegalType = 'Local' | 'Foreign' | 'Business';
export type DocumentType = 'IdCard' | 'Passport' | 'ResidencePermit' | 'RegistryExtract';
export type ResidentStatus = 'ErasmusStudent' | 'Resident';

export interface RegisterRequest {
  legalType: LegalType;
  fullName: string;
  email: string;
  password: string;
  country: string;
  phone?: string;
  address?: string;
  kyc: { documentType: DocumentType; documentNumber: string; consent: boolean };
  local?: { personalCode: string };
  foreign?: { nationality: string; status: ResidentStatus; university?: string; taxCountry: string };
  business?: {
    companyName: string;
    registrationCode: string;
    vatNumber?: string;
    industryCode?: string;
    representativePersonalCode: string;
  };
}

export interface RegistrationResult {
  userId: string;
  kycStatus: KycStatus;
  rejectionReasons: string[];
}

// SCR-02: TwoFactorSetup / TwoFactorStatus
export interface TwoFactorSetup {
  setupKey: string;
  otpAuthUri: string;
}

export interface TwoFactorStatus {
  twoFactorEnabled: boolean;
  kycStatus: KycStatus;
}
