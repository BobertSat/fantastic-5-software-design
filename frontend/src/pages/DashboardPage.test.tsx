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
