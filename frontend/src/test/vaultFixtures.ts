import type { Vault, VaultMember, Withdrawal } from '../api/vaults';
import { loginResult } from './fixtures';

// The signed-in user (fixtures.profile) is the admin of "Family trip"; Rasa and Tomas are the other members.

export const me = loginResult.userId;
export const rasa = '22222222-2222-4222-8222-222222222222';
export const tomas = '33333333-3333-4333-8333-333333333333';
export const stranger = '44444444-4444-4444-8444-444444444444';

const at = '2026-12-01T10:00:00Z';

export const member = (userId: string, status: VaultMember['status'] = 'Active', role: VaultMember['role'] = 'Member'): VaultMember => ({
  userId,
  role,
  status,
  invitedAt: at,
  respondedAt: status === 'Invited' ? null : at,
});

export const vaultId = 'vlt-1';

export const forming: Vault = {
  id: vaultId,
  name: 'Family trip',
  currency: 'EUR',
  status: 'Forming',
  threshold: 2,
  createdBy: me,
  createdAt: at,
  iban: null,
  balance: null,
  availableBalance: null,
  members: [member(me, 'Active', 'Admin'), member(rasa, 'Invited'), member(tomas, 'Invited')],
};

export const ready: Vault = { ...forming, members: [member(me, 'Active', 'Admin'), member(rasa), member(tomas)] };

export const active: Vault = {
  ...ready,
  status: 'Active',
  iban: 'LT601010012345678901',
  balance: 1850,
  availableBalance: 950,
};

/** Rasa's vault that invites the signed-in user. */
export const invitation: Vault = {
  ...forming,
  id: 'vlt-2',
  name: 'Flat deposit',
  createdBy: rasa,
  threshold: 3,
  members: [member(rasa, 'Active', 'Admin'), member(me, 'Invited'), member(tomas)],
};

export const withdrawalId = 'wdr-1';

/** Rasa asked for EUR 900 and approved it herself; it needs one more approval. */
export const pending: Withdrawal = {
  id: withdrawalId,
  vaultId,
  requestedBy: rasa,
  amount: 900,
  toIban: 'LT121000011101001000',
  reason: 'Hotel in Riga',
  status: 'Pending',
  approvals: 1,
  required: 2,
  createdAt: '2026-12-10T09:00:00Z',
  expiresAt: '2026-12-11T09:00:00Z',
  decidedAt: null,
  failureReason: null,
  failedStep: null,
  votes: [{ userId: rasa, decision: 'Approve', at: '2026-12-10T09:00:00Z' }],
};
