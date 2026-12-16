import { cleanup, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { Vault } from '../../api/vaults';
import { fakeApi, problem } from '../../test/fakeApi';
import { loginResult, profile } from '../../test/fixtures';
import { renderApp, signedInAs } from '../../test/render';
import { active, forming, invitation, member, me, pending, rasa, ready, stranger, tomas, vaultId } from '../../test/vaultFixtures';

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
    const progress = screen.getByText(/members needed have joined/);
    expect(progress).toHaveTextContent('1 of 3 members needed have joined · 2 more members to go');
    expect(screen.getByText('Withdrawals from this vault will need 2 members to approve.')).toBeInTheDocument();
  });

  it('lets the admin invite by e-mail (SCR-16) and shows them as invited, by name', async () => {
    const invited: Vault = { ...forming, members: [...forming.members, { ...member(stranger, 'Invited'), displayName: 'Laura M.' }] };
    const calls = open([forming, invited], { [`POST /api/vaults/${vaultId}/invitations`]: { status: 200, body: invited } });
    const user = userEvent.setup();

    const form = await screen.findByRole('form', { name: 'Invite a member' });
    await user.type(within(form).getByLabelText('E-mail'), ' laura.m@euroglobe.lt ');
    await user.click(within(form).getByRole('button', { name: 'Invite' }));

    expect(await within(form).findByRole('status')).toHaveTextContent('Invited.');
    expect(calls.find((c) => c.method === 'POST')?.body).toEqual({ email: 'laura.m@euroglobe.lt' });
    await vi.waitFor(() => expect(memberRows()).toContainEqual(['Laura M.', 'Member', 'Invited (waiting for them to accept)']));
    expect(within(form).getByLabelText('E-mail')).toHaveValue('');
  });

  it('checks the e-mail format before inviting', async () => {
    const calls = open([forming]);
    const user = userEvent.setup();

    const form = await screen.findByRole('form', { name: 'Invite a member' });
    await user.type(within(form).getByLabelText('E-mail'), 'laura');
    await user.click(within(form).getByRole('button', { name: 'Invite' }));

    expect(within(form).getByLabelText('E-mail')).toHaveAttribute('aria-invalid', 'true');
    expect(calls.filter((c) => c.method === 'POST')).toHaveLength(0);
  });

  it('shows an e-mail with no verified customer next to the field', async () => {
    open([forming], {
      [`POST /api/vaults/${vaultId}/invitations`]: {
        status: 400,
        body: { title: 'Invalid', code: 'VALIDATION_FAILED', errors: { email: ['There is no verified EuroGlobe customer with the e-mail ghost@example.com.'] } },
      },
    });
    const user = userEvent.setup();

    const form = await screen.findByRole('form', { name: 'Invite a member' });
    await user.type(within(form).getByLabelText('E-mail'), 'ghost@example.com');
    await user.click(within(form).getByRole('button', { name: 'Invite' }));

    expect(await within(form).findByText(/no verified EuroGlobe customer/)).toBeInTheDocument();
    expect(within(form).getByLabelText('E-mail')).toHaveAttribute('aria-invalid', 'true');
    expect(within(form).queryByRole('alert')).not.toBeInTheDocument();
  });

  it('explains a person who is already in the vault', async () => {
    open([forming], { [`POST /api/vaults/${vaultId}/invitations`]: problem(409, 'ALREADY_MEMBER') });
    const user = userEvent.setup();

    const form = await screen.findByRole('form', { name: 'Invite a member' });
    await user.type(within(form).getByLabelText('E-mail'), 'rasa@example.test');
    await user.click(within(form).getByRole('button', { name: 'Invite' }));

    expect(await within(form).findByRole('alert')).toHaveTextContent('This person is already invited or a member.');
  });

  it('keeps Finalize off, saying why, until 3 members have accepted', async () => {
    open([forming]);

    const finalize = await screen.findByRole('region', { name: 'Finalize' });
    // Two are invited already, so nobody new is needed: they only have to accept.
    expect(within(finalize).getByText('Waiting for 2 invited members to accept.')).toBeInTheDocument();
    expect(within(finalize).getByRole('button', { name: 'Finalize the vault' })).toBeDisabled();
  });

  it('says who to invite and who to wait for, when too few members have accepted', async () => {
    open([{ ...forming, members: [forming.members[0]] }]);
    let finalize = await screen.findByRole('region', { name: 'Finalize' });
    expect(within(finalize).getByText('Invite 2 more members.')).toBeInTheDocument();

    cleanup();
    open([{ ...forming, members: forming.members.slice(0, 2) }]);
    finalize = await screen.findByRole('region', { name: 'Finalize' });
    expect(within(finalize).getByText('Waiting for 1 invited member. Invite 1 more.')).toBeInTheDocument();
  });

  it('keeps Finalize off while more approvals are needed than members accepted', async () => {
    open([{ ...ready, threshold: 4 }]);

    const finalize = await screen.findByRole('region', { name: 'Finalize' });
    expect(within(finalize).getByText('Withdrawals will need 4 approvals, so at least 4 members must join. 3 have so far.')).toBeInTheDocument();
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

describe('SCR-17 an active vault', () => {
  afterEach(() => vi.useRealTimers());

  it('shows the balance, what is available and reserved, the IBAN and the approvals needed', async () => {
    open([active]);

    const account = await screen.findByRole('region', { name: 'Vault account' });
    expect(within(account).getByText('€1,850.00')).toBeInTheDocument();
    expect(within(account).getByText('€950.00')).toBeInTheDocument();
    expect(within(account).getByText(/€900.00 reserved by open requests/)).toBeInTheDocument();
    expect(within(account).getByText('LT60 1010 0123 4567 8901')).toBeInTheDocument();
    expect(within(account).getByText('2 of 3 members')).toBeInTheDocument();
    expect(within(account).getByRole('link', { name: 'Request a withdrawal' })).toHaveAttribute('href', `/vaults/${vaultId}/withdraw`);
    expect(within(account).getByRole('link', { name: 'transfer' })).toHaveAttribute('href', '/transfers/new');
  });

  it('lists the requests with their approvals and the time left to approve', async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-12-10T12:30:00Z'));
    open([active], {
      [`GET /api/vaults/${vaultId}/withdrawals`]: {
        status: 200,
        body: [pending, { ...pending, id: 'wdr-0', requestedBy: me, status: 'Executed', approvals: 2, reason: 'Ferry tickets' }],
      },
    });

    const requests = await screen.findByRole('table', { name: 'Withdrawal requests' });
    const rows = within(requests).getAllByRole('row').slice(1);
    expect(within(rows[0]).getByText('Member 22222222')).toBeInTheDocument();
    expect(within(rows[0]).getByText('€900.00')).toBeInTheDocument();
    expect(within(rows[0]).getByText('Waiting for approvals')).toBeInTheDocument();
    expect(within(rows[0]).getByText('1 of 2')).toBeInTheDocument();
    expect(within(rows[0]).getByText(/20 h 30 min left/)).toBeInTheDocument();
    expect(within(rows[1]).getByText('You')).toBeInTheDocument();
    expect(within(rows[1]).getByText('Paid out')).toBeInTheDocument();
    expect(within(rows[1]).getByText('—')).toBeInTheDocument();
  });

  it('says when there are no requests, and lists only members who accepted', async () => {
    open([{ ...active, members: [...active.members, member(stranger, 'Declined')] }]);

    expect(await screen.findByText('No withdrawals have been requested yet.')).toBeInTheDocument();
    expect(memberRows()).toHaveLength(3);
    expect(screen.queryByRole('form', { name: 'Invite a member' })).not.toBeInTheDocument();
  });

  it("says so when the vault's account can't be read", async () => {
    open([{ ...active, balance: null, availableBalance: null }]);

    const account = await screen.findByRole('region', { name: 'Vault account' });
    expect(within(account).getAllByText('Not available right now')).toHaveLength(2);
  });
});

describe('a failed profile load', () => {
  // The page needs the profile to know who "you" are; without it, show the error instead of loading forever.
  it('shows the error', async () => {
    open([forming], { 'GET /api/users/me': { status: 500, body: { title: 'Profile unavailable' } } });
    expect(await screen.findByText('Profile unavailable')).toBeInTheDocument();
    expect(screen.queryByText(/Loading/)).not.toBeInTheDocument();
  });
});
