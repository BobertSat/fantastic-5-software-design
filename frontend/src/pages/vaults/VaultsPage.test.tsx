import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { fakeApi, problem } from '../../test/fakeApi';
import { loginResult, profile } from '../../test/fixtures';
import { renderApp, signedInAs } from '../../test/render';
import { active, forming, invitation, me } from '../../test/vaultFixtures';

afterEach(() => vi.unstubAllGlobals());

type Routes = Parameters<typeof fakeApi>[0];

function open(vaults: unknown, overrides: Routes = {}) {
  const calls = fakeApi({
    'GET /api/users/me': { status: 200, body: profile },
    'GET /api/vaults': { status: 200, body: vaults },
    ...overrides,
  });
  signedInAs(loginResult);
  renderApp('/vaults');
  return calls;
}

describe('my vaults', () => {
  it('lists the vaults the user is in, with state, members and balance', async () => {
    open([active, { ...forming, id: 'vlt-3', name: 'Garden' }]);

    const list = await screen.findByRole('region', { name: 'My vaults' });
    const rows = within(list).getAllByRole('row').slice(1);
    expect(rows).toHaveLength(2);
    expect(within(rows[0]).getByText('Active')).toBeInTheDocument();
    expect(within(rows[0]).getByText('€1,850.00')).toBeInTheDocument();
    expect(within(rows[0]).getByRole('link', { name: 'Open Family trip' })).toHaveAttribute('href', `/vaults/${active.id}`);
    expect(within(rows[1]).getByText('Forming')).toBeInTheDocument();
    expect(within(rows[1]).getByText('—')).toBeInTheDocument();
  });

  it("shows the user's member id to give to a vault admin, with a copy button", async () => {
    const writeText = vi.fn().mockResolvedValue(undefined);
    open([]);
    // After setup(), which installs its own clipboard.
    const user = userEvent.setup();
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, configurable: true });

    const card = await screen.findByRole('region', { name: 'Your member id' });
    expect(within(card).getByText(me)).toBeInTheDocument();
    await user.click(within(card).getByRole('button', { name: 'Copy' }));

    expect(writeText).toHaveBeenCalledWith(me);
    expect(within(card).getByRole('button', { name: 'Copied' })).toBeInTheDocument();
  });

  it('keeps the id on screen when there is no clipboard', async () => {
    open([]);
    const user = userEvent.setup();
    Object.defineProperty(navigator, 'clipboard', { value: { writeText: () => Promise.reject(new Error('denied')) }, configurable: true });

    const card = await screen.findByRole('region', { name: 'Your member id' });
    await user.click(within(card).getByRole('button', { name: 'Copy' }));

    expect(within(card).getByRole('button', { name: 'Copy' })).toBeInTheDocument();
    expect(within(card).getByText(me)).toBeInTheDocument();
  });

  it('points a user without vaults to creating one', async () => {
    open([]);

    expect(await screen.findByText(/You are not in a vault yet/)).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Create a vault' })).toHaveAttribute('href', '/vaults/new');
    expect(screen.queryByRole('region', { name: 'Invitations' })).not.toBeInTheDocument();
  });

  it('is in the main navigation', async () => {
    open([]);

    const nav = await screen.findByRole('navigation', { name: 'Main' });
    expect(within(nav).getByRole('link', { name: 'Vaults' })).toHaveAttribute('href', '/vaults');
  });

  it('shows the error when the list fails to load', async () => {
    open([], { 'GET /api/vaults': { status: 500, body: { title: 'Down', detail: 'Vaults are unavailable.' } } });

    expect(await screen.findByRole('alert')).toHaveTextContent('Vaults are unavailable.');
  });
});

describe('SCR-16 invitations from /vaults', () => {
  it('lists an open invitation apart from the vaults, and accepting opens the vault', async () => {
    const calls = open([invitation], {
      [`POST /api/vaults/${invitation.id}/invitations/accept`]: { status: 200, body: invitation },
      [`GET /api/vaults/${invitation.id}`]: { status: 200, body: invitation },
    });
    const user = userEvent.setup();

    const invitations = await screen.findByRole('region', { name: 'Invitations' });
    expect(within(invitations).getByText(/3 approvals are needed/)).toBeInTheDocument();
    expect(screen.getByText(/You are not in a vault yet/)).toBeInTheDocument();
    await user.click(within(invitations).getByRole('button', { name: 'Accept the invitation to Flat deposit' }));

    expect(await screen.findByRole('heading', { name: /Flat deposit/ })).toBeInTheDocument();
    expect(calls.some((c) => c.method === 'POST' && c.url.endsWith('/invitations/accept'))).toBe(true);
  });

  it('declining removes the invitation from the list', async () => {
    let declined = false;
    const calls = open([], {
      'GET /api/vaults': () => ({ status: 200, body: declined ? [] : [invitation] }),
      [`POST /api/vaults/${invitation.id}/invitations/decline`]: () => {
        declined = true;
        return { status: 200, body: invitation };
      },
    });
    const user = userEvent.setup();

    const invitations = await screen.findByRole('region', { name: 'Invitations' });
    await user.click(within(invitations).getByRole('button', { name: 'Decline the invitation to Flat deposit' }));

    await vi.waitFor(() => expect(screen.queryByRole('region', { name: 'Invitations' })).not.toBeInTheDocument());
    expect(calls.filter((c) => c.method === 'POST')).toHaveLength(1);
  });

  it('explains an invitation that closed meanwhile', async () => {
    open([invitation], { [`POST /api/vaults/${invitation.id}/invitations/accept`]: problem(409, 'INVITATION_NOT_OPEN') });
    const user = userEvent.setup();

    const invitations = await screen.findByRole('region', { name: 'Invitations' });
    await user.click(within(invitations).getByRole('button', { name: 'Accept the invitation to Flat deposit' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('This invitation is no longer open.');
  });
});

describe('a failed profile load', () => {
  // The page needs the profile to know who "you" are; without it, show the error instead of loading forever.
  it('shows the error', async () => {
    open([active], { 'GET /api/users/me': { status: 500, body: { title: 'Profile unavailable' } } });
    expect(await screen.findByText('Profile unavailable')).toBeInTheDocument();
    expect(screen.queryByText(/Loading/)).not.toBeInTheDocument();
  });
});
