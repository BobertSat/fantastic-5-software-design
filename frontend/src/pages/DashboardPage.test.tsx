import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { DashboardView } from '../api/types';
import { fakeApi, problem } from '../test/fakeApi';
import { dashboard, loginResult, profile } from '../test/fixtures';
import { renderApp, signedInAs } from '../test/render';

afterEach(() => vi.unstubAllGlobals());

function showDashboard(view: DashboardView) {
  fakeApi({ 'GET /api/users/me': { status: 200, body: profile }, 'GET /api/dashboard': { status: 200, body: view } });
  signedInAs(loginResult);
  renderApp('/');
}

describe('dashboard', () => {
  it('shows balances, accounts and the user name', async () => {
    showDashboard(dashboard);
    const accounts = await screen.findByRole('region', { name: 'Accounts' });
    expect(within(accounts).getByText('€1,250.50')).toBeInTheDocument();
    expect(within(accounts).getByText('LT12 1000 0111 0100 1000')).toBeInTheDocument();
    expect(within(accounts).getByText('Blocked')).toBeInTheDocument();
    expect(await screen.findByText('Ona Testaitė')).toBeInTheDocument();
  });

  it('shows a shared vault in the accounts by its name (ADR-A005)', async () => {
    const vault = { id: 'g1', iban: 'LT991010012345678402', currency: 'EUR', type: 'Group', balance: 1230, availableBalance: 1100, status: 'Active', name: 'Flat Vilnius Vault' };
    showDashboard({ ...dashboard, accounts: { totals: [{ currency: 'EUR', balance: 2480.5, availableBalance: 2300 }], accounts: [...dashboard.accounts!.accounts, vault] } });
    const accounts = await screen.findByRole('region', { name: 'Accounts' });
    expect(within(accounts).getByText('€2,480.50')).toBeInTheDocument();
    const row = within(accounts).getByText('Flat Vilnius Vault').closest('tr')!;
    expect(row).toHaveTextContent('LT99 1010 0123 4567 8402');
    expect(row).toHaveTextContent('€1,230.00');
  });

  it('shows the EUR/USD rate and the vault votes waiting as notifications', async () => {
    showDashboard(dashboard);
    expect(await screen.findByText('EUR/USD: 1.0842')).toBeInTheDocument();
    expect(screen.getByText('Notifications: 2')).toHaveAttribute('title', 'Shared vault withdrawals waiting for your vote');
    expect(screen.queryByText('last known rate')).not.toBeInTheDocument();
  });

  it('marks a last known rate', async () => {
    showDashboard({ ...dashboard, eurUsd: { ...dashboard.eurUsd!, isStale: true } });
    expect(await screen.findByText('last known rate')).toBeInTheDocument();
  });

  it('shows the lease with a link to manage it', async () => {
    showDashboard(dashboard);
    const leasing = await screen.findByRole('region', { name: 'Car leasing' });
    expect(within(leasing).getByText('Audi Q4 e-tron')).toBeInTheDocument();
    expect(within(leasing).getByText(/Monthly: €429.00 \| Next due: 2026-12-28/)).toBeInTheDocument();
    expect(within(leasing).getByRole('link', { name: 'Manage leasing contract' })).toHaveAttribute('href', '/leasing/l1');
  });

  it('shows the shared vaults, their votes and the Shared Vaults button', async () => {
    showDashboard(dashboard);
    const vaults = await screen.findByRole('region', { name: 'Shared vaults' });
    expect(within(vaults).getByText('€1,230.00')).toBeInTheDocument();
    expect(within(vaults).getByText(/3 pending withdrawals, 2 waiting for your vote/)).toBeInTheDocument();
    expect(within(vaults).getByText('Inviting members')).toBeInTheDocument();
    expect(within(vaults).getByRole('link', { name: 'Shared Vaults' })).toHaveAttribute('href', '/vaults');
    // Each vault's row opens that vault.
    const rows = within(vaults).getAllByRole('link').filter((l) => l.getAttribute('href')?.startsWith('/vaults/'));
    expect(rows.length).toBe(dashboard.vaults!.length);
    rows.forEach((row, i) => expect(row).toHaveAttribute('href', `/vaults/${dashboard.vaults![i].vaultId}`));
  });

  it('explains no lease, no vault, and a vault balance that cannot be read', async () => {
    showDashboard({
      ...dashboard,
      leasing: [],
      vaults: [{ vaultId: 'v3', name: 'Car fund', status: 'Active', balance: null, availableBalance: null, pendingWithdrawals: 1, awaitingMyVote: 0 }],
      eurUsd: null,
      notifications: 0,
      unavailable: ['exchange rate'],
    });
    expect(await screen.findByRole('link', { name: 'Browse cars' })).toHaveAttribute('href', '/leasing/catalog');
    const vaults = screen.getByRole('region', { name: 'Shared vaults' });
    expect(within(vaults).getByText('balance unavailable')).toBeInTheDocument();
    expect(within(vaults).getByText(/1 pending withdrawal$/)).toBeInTheDocument();
    expect(screen.queryByText(/EUR\/USD/)).not.toBeInTheDocument();
    expect(screen.getByText('Notifications: 0')).toBeInTheDocument();
    expect(screen.getByRole('status')).toHaveTextContent('unavailable: exchange rate.');
  });

  it('shows an empty vault card', async () => {
    showDashboard({ ...dashboard, vaults: [] });
    expect(await screen.findByText('You are not in a shared vault yet.')).toBeInTheDocument();
  });

  it('leaves out leasing and vaults when their modules are down', async () => {
    showDashboard({ ...dashboard, leasing: null, vaults: null, unavailable: ['leasing', 'vaults'] });
    expect(await screen.findByRole('status')).toHaveTextContent('unavailable: leasing, vaults.');
    expect(screen.queryByRole('region', { name: 'Car leasing' })).not.toBeInTheDocument();
    expect(screen.queryByRole('region', { name: 'Shared vaults' })).not.toBeInTheDocument();
  });

  it('opens the transfer screen from New Transfer (ADR-A006)', async () => {
    showDashboard(dashboard);
    await userEvent.setup().click(await screen.findByRole('link', { name: '+ New Transfer' }));
    expect(await screen.findByRole('heading', { name: 'New transfer' })).toBeInTheDocument();
  });

  it('shows investments, allocations, the chart and the yield estimate', async () => {
    showDashboard(dashboard);
    const investments = await screen.findByRole('region', { name: 'Investments' });
    expect(within(investments).getByText('€110.00')).toBeInTheDocument();
    expect(within(investments).getByText('€10.00 (+10.00%)')).toHaveClass('gain');
    expect(within(investments).getByText('€42.30')).toBeInTheDocument();
    expect(within(investments).getByText('saved via round-ups (round-ups on)')).toBeInTheDocument();
    expect(within(investments).getByRole('link', { name: 'EDA feed' })).toHaveAttribute('href', '/investments/round-ups');
    expect(within(investments).getByText('70.0%')).toBeInTheDocument();
    expect(within(investments).getAllByText('—')).toHaveLength(2);
    expect(within(investments).getByRole('img', { name: /Portfolio value from 2026-11-01 to 2026-12-01/ })).toBeInTheDocument();
    expect(within(investments).getByText('+12.50%')).toBeInTheDocument();
  });

  it('handles a new customer: no accounts, a loss, missing prices and no estimate yet', async () => {
    showDashboard({
      ...dashboard,
      accounts: { totals: [], accounts: [] },
      investments: {
        ...dashboard.investments!,
        profitEur: -5,
        profitPercent: -5,
        pricesComplete: false,
        roundUpsEnabled: false,
        allocations: [],
        history: [dashboard.investments!.history[0]],
        yieldEstimate: null,
      },
    });
    expect(await screen.findByText('You have no accounts yet.')).toBeInTheDocument();
    expect(screen.getByText('-€5.00 (-5.00%)')).toHaveClass('loss');
    expect(screen.getByText('saved via round-ups (round-ups off)')).toBeInTheDocument();
    expect(screen.getByText(/Some prices are missing/)).toBeInTheDocument();
    expect(screen.getByText('The chart appears after two daily snapshots.')).toBeInTheDocument();
    expect(screen.getByText('Available after 30 days of history.')).toBeInTheDocument();
  });

  it('shows the other sections when one is unavailable', async () => {
    showDashboard({ ...dashboard, investments: null, unavailable: ['investments'] });
    expect(await screen.findByRole('status')).toHaveTextContent('temporarily unavailable: investments');
    expect(screen.getByRole('region', { name: 'Accounts' })).toBeInTheDocument();
    expect(screen.queryByRole('region', { name: 'Investments' })).not.toBeInTheDocument();
  });

  it('draws a flat history without dividing by zero', async () => {
    const flat = [
      { date: '2026-11-01', valueEur: 100, investedEur: 100 },
      { date: '2026-11-02', valueEur: 100, investedEur: 100 },
    ];
    showDashboard({ ...dashboard, investments: { ...dashboard.investments!, history: flat } });
    const chart = await screen.findByRole('img', { name: /Portfolio value/ });
    expect(chart.querySelector('polyline.value')?.getAttribute('points')).not.toContain('NaN');
  });

  it('shows an error when the dashboard cannot be loaded', async () => {
    fakeApi({ 'GET /api/users/me': { status: 200, body: profile }, 'GET /api/dashboard': { status: 503, body: { title: 'Service unavailable' } } });
    signedInAs(loginResult);
    renderApp('/');
    expect(await screen.findByRole('alert')).toHaveTextContent('Service unavailable');
  });

  it('shows a connection error when the API is down', async () => {
    fakeApi({});
    signedInAs(loginResult);
    renderApp('/');
    expect(await screen.findByRole('alert')).toHaveTextContent('Cannot reach the server');
  });

  it('goes back to login when the token is rejected', async () => {
    fakeApi({ 'GET /api/users/me': problem(401, 'UNAUTHENTICATED'), 'GET /api/dashboard': problem(401, 'UNAUTHENTICATED') });
    signedInAs(loginResult);
    renderApp('/');
    expect(await screen.findByRole('form', { name: 'Sign in' })).toBeInTheDocument();
    expect(sessionStorage.getItem('euroglobe.session')).toBeNull();
  });

  it('signs out', async () => {
    showDashboard(dashboard);
    await userEvent.setup().click(await screen.findByRole('button', { name: 'Sign out' }));
    expect(await screen.findByRole('form', { name: 'Sign in' })).toBeInTheDocument();
    expect(sessionStorage.getItem('euroglobe.session')).toBeNull();
  });
});
