import { screen, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { fakeApi } from '../../test/fakeApi';
import { dashboard, loginResult, profile } from '../../test/fixtures';
import { active, approved, listItem, rejected } from '../../test/mortgageFixtures';
import { renderApp, signedInAs } from '../../test/render';

afterEach(() => vi.unstubAllGlobals());

function openDashboard(mortgages: { status: number; body?: unknown }) {
  fakeApi({
    'GET /api/users/me': { status: 200, body: profile },
    'GET /api/dashboard': { status: 200, body: dashboard },
    'GET /api/mortgages': mortgages,
  });
  signedInAs(loginResult);
  renderApp('/');
}

describe('SCR-05 mortgage card', () => {
  it('shows the open mortgages like the wireframe: principal, rate and next payment', async () => {
    openDashboard({ status: 200, body: [listItem({ ...active, remainingPrincipal: 185420 }), listItem(approved), listItem({ ...rejected, id: 'r' })] });

    const card = await screen.findByRole('region', { name: 'Smart mortgage' });
    expect(await within(card).findByText(/Principal €185,420.00 \| Rate 4.15% \(Var\) \| Next €1,072.31/)).toBeInTheDocument();
    expect(within(card).getByRole('link', { name: 'View details / Repay early' })).toHaveAttribute('href', '/mortgages/m-1');
    expect(within(card).getByRole('link', { name: 'Continue to signing' })).toBeInTheDocument();
    expect(within(card).queryByText('Rejected')).not.toBeInTheDocument();
  });

  it('shows a fixed rate', async () => {
    openDashboard({ status: 200, body: [listItem({ ...active, rateType: 'Fixed', annualRate: 0.0365, monthlyPayment: 1017.41 })] });

    expect(await screen.findByText(/Rate 3.65% \(Fixed\) \| Next €1,017.41/)).toBeInTheDocument();
  });

  it('invites to apply when there is no open mortgage', async () => {
    openDashboard({ status: 200, body: [listItem(rejected)] });

    expect(await screen.findByRole('link', { name: 'See what you could borrow' })).toHaveAttribute('href', '/mortgages/apply');
  });

  it('keeps the rest of the dashboard when mortgages fail', async () => {
    openDashboard({ status: 503, body: { title: 'Down' } });

    expect(await screen.findByText('Mortgages are temporarily unavailable.')).toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Overview' })).toBeInTheDocument();
  });
});
