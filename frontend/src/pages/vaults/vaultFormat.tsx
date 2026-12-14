import { ApiError, errorMessage } from '../../api/client';
import type { MemberStatus, Vault, VaultStatus, WithdrawalStatus } from '../../api/vaults';

// The API's rules (Vault.MinActiveMembers, MinThreshold, VaultsOptions.MaxMembers default). The API checks them
// again; these only let the screens explain early why a button is off (ADR-V008).
export const MinActiveMembers = 3;
export const MinThreshold = 2;
export const MaxMembers = 10;

const emailPattern = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

/**
 * A typed e-mail, trimmed, or null if it doesn't look like one. Whether it belongs to a verified customer only the API
 * knows (ADR-S008), so this only catches typos before sending.
 */
export function parseEmail(text: string): string | null {
  const value = text.trim();
  return emailPattern.test(value) ? value : null;
}

export const invalidEmail = 'Enter an e-mail like laura.m@euroglobe.lt.';

/** The members' SCR-16 names ("Jonas K.") by user id, for <MemberName>. */
export function memberNames(vault?: Vault): Record<string, string> {
  return Object.fromEntries((vault?.members ?? []).filter((m) => m.displayName).map((m) => [m.userId, m.displayName as string]));
}

/** "You" for the signed-in user, otherwise the member's name, or a short id when the name can't be read. */
export function MemberName({ userId, me, names }: { userId: string; me?: string; names?: Record<string, string> }) {
  if (userId === me) {
    return <strong>You</strong>;
  }
  const name = names?.[userId];
  return <span title={userId}>{name ?? `Member ${userId.slice(0, 8)}`}</span>;
}

export const memberStatusLabels: Record<MemberStatus, string> = {
  Invited: 'Invited (waiting for them to accept)',
  Active: 'Member',
  Declined: 'Declined',
};

export function activeMembers(vault: Vault) {
  return vault.members.filter((m) => m.status === 'Active').length;
}

export function isAdmin(vault: Vault, me?: string) {
  return vault.members.some((m) => m.userId === me && m.role === 'Admin');
}

export function myStatus(vault: Vault, me?: string): MemberStatus | undefined {
  return vault.members.find((m) => m.userId === me)?.status;
}

const vaultLabels: Record<VaultStatus, string> = { Forming: 'Forming', Active: 'Active' };

export function VaultBadge({ status }: { status: VaultStatus }) {
  return <span className={`state state-${status.toLowerCase()}`}>{vaultLabels[status]}</span>;
}

const withdrawalLabels: Record<WithdrawalStatus, string> = {
  Pending: 'Waiting for approvals',
  Executed: 'Paid out',
  Rejected: 'Rejected',
  Expired: 'Expired',
};

export function WithdrawalBadge({ status }: { status: WithdrawalStatus }) {
  return <span className={`state state-${status.toLowerCase()}`}>{withdrawalLabels[status]}</span>;
}

const messages: Record<string, string> = {
  INVALID_TOTP: 'That code is not valid. Enter the current code from your authenticator app.',
  INSUFFICIENT_FUNDS: "There isn't enough available money in the vault. Money already reserved by open requests can't be used.",
  ALREADY_VOTED: 'You have already voted on this request.',
  WITHDRAWAL_EXPIRED: 'The 24 hours to approve this request are over. The reserved money was released.',
  ALREADY_MEMBER: 'This person is already invited or a member.',
  MAX_MEMBERS_REACHED: 'The vault has as many members as it can have.',
  NOT_ENOUGH_MEMBERS: `A vault needs at least ${MinActiveMembers} members who accepted before it can be finalized.`,
  THRESHOLD_TOO_HIGH: 'More approvals are required than there are members who accepted. Wait for more members to accept.',
  NOT_VAULT_ADMIN: 'Only the vault admin can do that.',
  INVITATION_NOT_OPEN: 'This invitation is no longer open.',
  INVALID_VAULT_STATE: 'The vault has changed meanwhile. Reload the page to see it.',
  INVALID_WITHDRAWAL_STATE: 'This request has already been decided. Reload the page to see the result.',
  VAULT_ACCOUNT_UNAVAILABLE: "The vault's account can't be reached right now. Please try again later.",
  VAULT_NOT_FOUND: "This vault was not found, or you're not one of its members.",
  WITHDRAWAL_NOT_FOUND: 'This request was not found.',
};

/** A customer-facing message for a failed vault call: known codes get their own text, others the API's message. */
export function vaultError(error: unknown): string {
  return (error instanceof ApiError && error.code && messages[error.code]) || errorMessage(error);
}
