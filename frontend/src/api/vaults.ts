// Shared vaults API (SCR-15 to SCR-20, ADR-V004, ADR-V005). Types mirror EuroGlobe.Vaults' views; enums are their
// names, money is EUR, times are ISO 8601 with an offset.
// Kept apart from types.ts/endpoints.ts so vault screens don't conflict with other modules' changes.
import { apiRequest } from './client';

export type VaultStatus = 'Forming' | 'Active';
export type VaultRole = 'Admin' | 'Member';
export type MemberStatus = 'Invited' | 'Active' | 'Declined';
export type WithdrawalStatus = 'Pending' | 'Executed' | 'Rejected' | 'Expired';
export type WithdrawalDecision = 'Approve' | 'Reject';
/** The Chain of Responsibility's handlers in the order they run (ADR-V003); it stops at the first that fails. */
export type ChainStep = 'Balance' | 'Signatures' | 'Payment';

// VaultMemberView
export interface VaultMember {
  userId: string;
  role: VaultRole;
  status: MemberStatus;
  invitedAt: string;
  respondedAt: string | null;
  /** SCR-16's "Jonas K." from the Identity module (ADR-S008); null when it can't be read. */
  displayName?: string | null;
}

// VaultView: the IBAN and balances are null until the vault is Active, or when its account can't be read.
export interface Vault {
  id: string;
  name: string;
  currency: string;
  status: VaultStatus;
  threshold: number;
  createdBy: string;
  createdAt: string;
  iban: string | null;
  balance: number | null;
  availableBalance: number | null;
  members: VaultMember[];
}

// CreateVaultBody
export interface CreateVaultRequest {
  name: string;
  currency: 'EUR';
  /** By e-mail, as on SCR-16; the API finds each verified customer (ADR-S008). */
  memberEmails: string[];
  threshold: number;
}

// CreateWithdrawalBody
export interface CreateWithdrawalRequest {
  amount: number;
  toIban: string;
  reason: string;
  totpCode: string;
}

// WithdrawalCreatedView
export interface WithdrawalCreated {
  id: string;
  status: WithdrawalStatus;
  approvals: number;
  required: number;
  expiresAt: string;
}

// WithdrawalDecisionView
export interface WithdrawalDecisionResult {
  status: WithdrawalStatus;
  approvals: number;
  required: number;
  failureReason: string | null;
  failedStep?: ChainStep | null;
}

// WithdrawalVoteView
export interface WithdrawalVote {
  userId: string;
  decision: WithdrawalDecision;
  at: string;
}

// WithdrawalView
export interface Withdrawal {
  id: string;
  vaultId: string;
  requestedBy: string;
  amount: number;
  toIban: string;
  reason: string;
  status: WithdrawalStatus;
  approvals: number;
  required: number;
  createdAt: string;
  expiresAt: string;
  decidedAt: string | null;
  failureReason: string | null;
  /** Which handler stopped a Rejected request; absent from an API that predates it, null when a vote rejected it. */
  failedStep?: ChainStep | null;
  votes: WithdrawalVote[];
}

const base = '/api/vaults';

export const getVaults = () => apiRequest<Vault[]>('GET', base);

export const getVault = (id: string) => apiRequest<Vault>('GET', `${base}/${id}`);

export const createVault = (request: CreateVaultRequest) => apiRequest<Vault>('POST', base, request);

/** SCR-16: invites the customer with this e-mail; 400 with an `email` field error when there is none (ADR-S008). */
export const inviteMember = (id: string, email: string) => apiRequest<Vault>('POST', `${base}/${id}/invitations`, { email });

export const acceptInvitation = (id: string) => apiRequest<Vault>('POST', `${base}/${id}/invitations/accept`);

export const declineInvitation = (id: string) => apiRequest<Vault>('POST', `${base}/${id}/invitations/decline`);

export const finalizeVault = (id: string) => apiRequest<Vault>('POST', `${base}/${id}/finalize`);

export const getWithdrawals = (vaultId: string) => apiRequest<Withdrawal[]>('GET', `${base}/${vaultId}/withdrawals`);

export const getWithdrawal = (vaultId: string, id: string) => apiRequest<Withdrawal>('GET', `${base}/${vaultId}/withdrawals/${id}`);

export const requestWithdrawal = (vaultId: string, request: CreateWithdrawalRequest) =>
  apiRequest<WithdrawalCreated>('POST', `${base}/${vaultId}/withdrawals`, request);

export const decideWithdrawal = (vaultId: string, id: string, decision: WithdrawalDecision, totpCode: string) =>
  apiRequest<WithdrawalDecisionResult>('POST', `${base}/${vaultId}/withdrawals/${id}/approve`, { decision, totpCode });
