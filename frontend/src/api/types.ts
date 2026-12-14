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

// EuroGlobe.Identity.Documents.KycDocumentKind / KycDocumentView (ADR-S007)
export type KycDocumentKind = 'IdentityDocument' | 'StudentCertificate' | 'RegistryExtract' | 'ProofOfAddress';

export interface KycDocumentView {
  id: string;
  kind: KycDocumentKind;
  fileName: string;
  contentType: string;
  sizeBytes: number;
  sha256: string;
  uploadedAt: string;
}

// EuroGlobe.Dashboard.DashboardView (ADR-D001)
export interface DashboardView {
  generatedAt: string;
  accounts: AccountsSection | null;
  investments: InvestmentsSection | null;
  /** Null when that module couldn't be loaded (named in unavailable). */
  leasing: LeaseView[] | null;
  vaults: VaultView[] | null;
  eurUsd: ExchangeRateView | null;
  /** Vault withdrawals waiting for this user's vote. */
  notifications: number;
  unavailable: string[];
}

export interface LeaseView {
  contractId: string;
  vehicleModel: string;
  state: string;
  monthlyFee: number;
  nextBillingDate: string | null;
}

export interface VaultView {
  vaultId: string;
  name: string;
  status: 'Forming' | 'Active';
  balance: number | null;
  availableBalance: number | null;
  pendingWithdrawals: number;
  awaitingMyVote: number;
}

/** 1 base = rate quote (EUR/USD 1.08: 1 EUR = 1.08 USD). */
export interface ExchangeRateView {
  base: string;
  quote: string;
  rate: number;
  asOf: string;
  isStale: boolean;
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
  /** The vault's name on a shared vault's account; only the dashboard sends it. */
  name?: string | null;
}

export interface TransferRequest {
  toIban: string;
  amount: number;
  currency: string;
  totpCode: string;
}

export interface TransferResult {
  transferId: string;
  status: string;
}

/** A card as SCR-21 shows it (GET /api/cards, member 1). */
export interface CardView {
  id: string;
  accountId: string;
  type: string;
  status: string;
  maskedNumber: string;
  holderName: string;
  expiryDate: string;
  dailyLimit: number;
  spentToday: number;
  hasPin: boolean;
  createdAt: string;
}

// EuroGlobe.Identity.Cards.IssueCardRequest / IssuedCard / ChangeCardLimitRequest / ChangeCardPinRequest (ADR-S006)
export interface IssueCardRequest {
  accountId: string;
  type: 'Virtual' | 'Physical';
  dailyLimit?: number;
  /** 4 digits; physical cards only. */
  pin?: string;
}

/** The full card number is in this response only. */
export interface IssuedCard {
  card: CardView;
  cardNumber: string;
}

export interface ChangeCardLimitRequest {
  dailyLimit: number;
  /** Needed only to raise the limit. */
  totpCode?: string;
}

export interface ChangeCardPinRequest {
  newPin: string;
  totpCode: string;
}

export interface CardPaymentRequest {
  amount: number;
  currency: string;
  merchant: string;
}

/** SCR-22. totalCharged is the purchase only; Investments charges the round-up separately (ADR-P001). */
export interface CardPaymentReceipt {
  transactionId: string;
  merchant: string;
  amount: number;
  roundUpAmount: number;
  totalCharged: number;
  currency: string;
}

/** One ledger entry of an account; a negative amount is money going out. */
export interface TransactionView {
  id: string;
  accountId: string;
  type: string;
  amount: number;
  currency: string;
  description: string;
  counterpartyIban: string | null;
  reference: string | null;
  createdAt: string;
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
  /** SCR-05 "Total Saved via Round-Ups": all money card round-ups have put in (ADR-I011). */
  roundUpsInvestedEur: number;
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

// EuroGlobe.Investments.Application views (ADR-I007/I008/I009). Money in EUR; a price can be stale or missing.
export interface PriceView {
  priceEur: number;
  asOf: string;
  source: string;
  isStale: boolean;
}

export interface AssetView {
  symbol: string;
  name: string;
  type: 'Crypto' | 'Etf';
  price: PriceView | null;
}

export interface HoldingView {
  asset: string;
  name: string;
  units: number;
  investedEur: number;
  averageBuyPriceEur: number;
  price: PriceView | null;
  valueEur: number | null;
  profitEur: number | null;
  profitPercent: number | null;
  allocationPercent: number | null;
}

export interface PortfolioView {
  investedEur: number;
  valueEur: number;
  profitEur: number;
  profitPercent: number;
  pricesComplete: boolean;
  holdings: HoldingView[];
  /** All money ever invested through card round-ups (SCR-23 "Cumulative Round-Ups"), also what was sold since. */
  roundUpsInvestedEur: number;
}

// amountEur: paid for a buy, paid out for a sale (ADR-I010).
export interface OrderView {
  id: string;
  asset: string;
  side: 'Buy' | 'Sell';
  amountEur: number;
  priceEur: number;
  units: number;
  source: 'RoundUp' | 'Manual';
  executedAt: string;
}

export interface PerformanceView {
  from: string;
  to: string;
  gainEur: number;
  gainPercent: number;
  points: HistoryPoint[];
}

export interface BuyRequest {
  asset: string;
  amountEur: number;
  totpCode: string;
  /** Which EUR account pays; without it the API takes the first one. */
  accountId?: string;
}

// A number of units, or all = true for the whole holding (ADR-I010).
export interface SellRequest {
  asset: string;
  units?: number;
  all?: boolean;
  totpCode: string;
  /** Which EUR account gets the money; without it the API takes the first one. */
  accountId?: string;
}

export interface RoundUpAllocation {
  asset: string;
  percent: number;
}

export interface RoundUpSettingsView {
  enabled: boolean;
  multiplier: number;
  minMultiplier: number;
  maxMultiplier: number;
  allocations: RoundUpAllocation[];
}

export interface UpdateRoundUpSettings {
  enabled: boolean;
  multiplier: number;
  allocations: RoundUpAllocation[];
}

export interface RoundUpView {
  transactionId: string;
  /** The payment's round-up to the next euro. */
  roundedAmountEur: number;
  /** After the multiplier: what is charged and invested. */
  amountEur: number;
  status: 'Pending' | 'Charged' | 'Completed' | 'Skipped' | 'Failed';
  reasonCode: string | null;
  createdAt: string;
  /** What an invested round-up bought, one entry per asset of the split; empty until it is invested. */
  orders: RoundUpOrderView[];
}

export interface RoundUpOrderView {
  asset: string;
  units: number;
  priceEur: number;
  amountEur: number;
}
