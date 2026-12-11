import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { Vault } from '../../api/vaults';
import { fakeApi, problem } from '../../test/fakeApi';
import { loginResult, profile } from '../../test/fixtures';
import { renderApp, signedInAs } from '../../test/render';
import { active, forming, invitation, member, me, rasa, ready, stranger, tomas, vaultId } from '../../test/vaultFixtures';

afterEach(() => vi.unstubAllGlobals());

type Routes = Parameters<typeof fakeApi>[0];

/** Opens a vault page; `states` are what GET returns on each load (the last one repeats). */
function open(states: Vault[], overrides: Routes = {}) {
  let loads = 0;
  const id = states[0].id;
  const calls = fakeApi({
    'GET /api/users/me': { status: 200, body: profile },
    'GET /api/vaults': { status: 200, body: [] },
    [`GET /api/vaults/${id}`]: () => ({ status: 200, body: states[Math.min(loads++, states.length - 1)] }),
    [`GET /api/vaults/${id}/withdrawals`]: { status: 200, body: [] },
    ...overrides,
  });
  signedInAs(loginResult);
  renderApp(`/vaults/${id}`);
  return calls;
}

function memberRows() {
  return within(screen.getByRole('table', { name: 'Members' }))
    .getAllByRole('row')
    .slice(1)
    .map((row) => within(row).getAllByRole('cell').map((cell) => cell.textContent));
}

describe('SCR-16 a forming vault', () => {
  it('lists the members with their status, the signed-in user as You', async () => {
    open([forming]);

    expect(await screen.findByRole('heading', { name: /Family trip/ })).toHaveTextContent('Forming');
    expect(memberRows()).toEqual([
      ['You', 'Admin', 'Member'],
      ['Member 22222222', 'Member', 'Invited (waiting for them to accept)'],
      ['Member 33333333', 'Member', 'Invited (waiting for them to accept)'],
    ]);
    expect(screen.getByTitle(rasa)).toBeInTheDocument();
    expect(screen.getByText(/1 of at least 3 members have accepted/)).toBeInTheDocument();
  });

  it('lets the admin invite by member id and shows them as invited', async () => {
    const invited: Vault = { ...forming, members: [...forming.members, member(stranger, 'Invited')] };
    const calls = open([forming, invited], { [`POST /api/vaults/${vaultId}/invitations`]: { status: 200, body: invited } });
    const user = userEvent.setup();

    const form = await screen.findByRole('form', { name: 'Invite a member' });
    await user.type(within(form).getByLabelText('Member id'), ` ${stranger} `);
    await user.click(within(form).getByRole('button', { name: 'Invite' }));

    expect(await within(form).findByRole('status')).toHaveTextContent('Invited.');
    expect(calls.find((c) => c.method === 'POST')?.body).toEqual({ userId: stranger });
    await vi.waitFor(() => expect(memberRows()).toContainEqual(['Member 44444444', 'Member', 'Invited (waiting for them to accept)']));
    expect(within(form).getByLabelText('Member id')).toHaveValue('');
  });

  it('checks only the format of the id before inviting', async () => {
    const calls = open([forming]);
    const user = userEvent.setup();

    const form = await screen.findByRole('form', { name: 'Invite a member' });
    await user.type(within(form).getByLabelText('Member id'), 'rasa@example.test');
    await user.click(within(form).getByRole('button', { name: 'Invite' }));

    expect(within(form).getByLabelText('Member id')).toHaveAttribute('aria-invalid', 'true');
    expect(calls.filter((c) => c.method === 'POST')).toHaveLength(0);
  });

  it('explains an id that is already in the vault', async () => {
    open([forming], { [`POST /api/vaults/${vaultId}/invitations`]: problem(409, 'ALREADY_MEMBER') });
    const user = userEvent.setup();

    const form = await screen.findByRole('form', { name: 'Invite a member' });
    await user.type(within(form).getByLabelText('Member id'), rasa);
    await user.click(within(form).getByRole('button', { name: 'Invite' }));

    expect(await within(form).findByRole('alert')).toHaveTextContent('This person is already invited or a member.');
  });

  it('keeps Finalize off, saying why, until 3 members have accepted', async () => {
    open([forming]);

    const finalize = await screen.findByRole('region', { name: 'Finalize' });
    expect(within(finalize).getByText('At least 3 members must accept first; 1 have.')).toBeInTheDocument();
    expect(within(finalize).getByRole('button', { name: 'Finalize the vault' })).toBeDisabled();
  });

  it('keeps Finalize off while more approvals are needed than members accepted', async () => {
    open([{ ...ready, threshold: 4 }]);

    const finalize = await screen.findByRole('region', { name: 'Finalize' });
    expect(within(finalize).getByText('4 approvals are needed, but only 3 members have accepted.')).toBeInTheDocument();
    expect(within(finalize).getByRole('button', { name: 'Finalize the vault' })).toBeDisabled();
  });

  it('finalizes a ready vault and shows its account', async () => {
    const calls = open([ready, active], { [`POST /api/vaults/${vaultId}/finalize`]: { status: 200, body: active } });
    const user = userEvent.setup();

    const finalize = await screen.findByRole('region', { name: 'Finalize' });
    await user.click(within(finalize).getByRole('button', { name: 'Finalize the vault' }));

    expect(await screen.findByText('LT60 1010 0123 4567 8901')).toBeInTheDocument();
    expect(screen.getByRole('heading', { name: /Family trip/ })).toHaveTextContent('Active');
    expect(calls.filter((c) => c.method === 'POST' && c.url.endsWith('/finalize'))).toHaveLength(1);
  });

  it('explains a finalize the API refuses', async () => {
    open([ready], { [`POST /api/vaults/${vaultId}/finalize`]: problem(422, 'NOT_ENOUGH_MEMBERS') });
    const user = userEvent.setup();

    const finalize = await screen.findByRole('region', { name: 'Finalize' });
    await user.click(within(finalize).getByRole('button', { name: 'Finalize the vault' }));

    expect(await within(finalize).findByRole('alert')).toHaveTextContent('A vault needs at least 3 members who accepted');
  });

  it('shows a member who is not the admin neither invite nor finalize', async () => {
    open([{ ...ready, createdBy: rasa, members: [member(rasa, 'Active', 'Admin'), member(me), member(tomas)] }]);

    expect(await screen.findByRole('region', { name: 'Members' })).toBeInTheDocument();
    expect(screen.queryByRole('form', { name: 'Invite a member' })).not.toBeInTheDocument();
    expect(screen.queryByRole('region', { name: 'Finalize' })).not.toBeInTheDocument();
  });
});

describe('SCR-16 an invitee', () => {
  it('accepts and becomes a member', async () => {
    const accepted: Vault = { ...invitation, members: [member(rasa, 'Active', 'Admin'), member(me), member(tomas)] };
    open([invitation, accepted], { [`POST /api/vaults/${invitation.id}/invitations/accept`]: { status: 200, body: accepted } });
    const user = userEvent.setup();

    const answer = await screen.findByRole('region', { name: 'You are invited' });
    await user.click(within(answer).getByRole('button', { name: 'Accept' }));

    await vi.waitFor(() => expect(memberRows()[1]).toEqual(['You', 'Member', 'Member']));
    expect(screen.queryByRole('region', { name: 'You are invited' })).not.toBeInTheDocument();
  });

  it('declines and goes back to the vault list', async () => {
    open([invitation], { [`POST /api/vaults/${invitation.id}/invitations/decline`]: { status: 200, body: invitation } });
    const user = userEvent.setup();

    const answer = await screen.findByRole('region', { name: 'You are invited' });
    await user.click(within(answer).getByRole('button', { name: 'Decline' }));

    expect(await screen.findByRole('heading', { name: 'Shared vaults' })).toBeInTheDocument();
  });

  it('explains an invitation that is no longer open', async () => {
    open([invitation], { [`POST /api/vaults/${invitation.id}/invitations/decline`]: problem(409, 'INVITATION_NOT_OPEN') });
    const user = userEvent.setup();

    const answer = await screen.findByRole('region', { name: 'You are invited' });
    await user.click(within(answer).getByRole('button', { name: 'Decline' }));

    expect(await within(answer).findByRole('alert')).toHaveTextContent('This invitation is no longer open.');
  });
});

describe('a vault that cannot be opened', () => {
  it("says so when it doesn't exist or the user isn't a member", async () => {
    open([forming], { [`GET /api/vaults/${vaultId}`]: problem(404, 'VAULT_NOT_FOUND', 'Vault vlt-1 was not found.') });

    expect(await screen.findByRole('alert')).toHaveTextContent('Vault vlt-1 was not found.');
  });
});
