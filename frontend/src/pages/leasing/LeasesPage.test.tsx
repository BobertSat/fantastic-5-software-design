import { screen, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { fakeApi } from '../../test/fakeApi';
import { loginResult, profile } from '../../test/fixtures';
import { active, draft, porsche, vehicles } from '../../test/leasingFixtures';
import { renderApp, signedInAs } from '../../test/render';

afterEach(() => vi.unstubAllGlobals());

function open(leases: unknown, status = 200) {
  fakeApi({
    'GET /api/users/me': { status: 200, body: profile },
    'GET /api/leasing/vehicles': { status: 200, body: vehicles },
    'GET /api/leasing': { status, body: leases },
  });
  signedInAs(loginResult);
  renderApp('/leasing');
}

describe('my leases', () => {
  it('lists every lease and quote with its state, fee and next payment', async () => {
    open([
      { ...active, id: 'lsg-2' },
      { ...draft, id: 'lsg-3', vehicleId: porsche.id, status: 'Rejected', rejectionReason: 'Insurer declined' },
      draft,
    ]);

    const table = await screen.findByRole('table');
    const rows = within(table).getAllByRole('row').slice(1);
    expect(rows.map((r) => within(r).getAllByRole('cell')[1].textContent)).toEqual(['Active', 'Rejected', 'Quote']);
    expect(within(rows[0]).getByText('€428.42')).toBeInTheDocument();
    expect(within(rows[0]).getByText('29 Dec 2026')).toBeInTheDocument();
    expect(within(rows[1]).getByText(/Porsche Taycan 4S/)).toBeInTheDocument();
    expect(within(rows[2]).getByRole('link', { name: 'Continue the Audi Q4 45 e-tron lease quoted on 29 Nov 2026' })).toHaveAttribute(
      'href',
      `/leasing/${draft.id}`,
    );
    expect(within(rows[0]).getByRole('link', { name: /^Open the Audi/ })).toHaveAttribute('href', '/leasing/lsg-2');
  });

  it('points a customer without leases to the catalog', async () => {
    open([]);

    expect(await screen.findByText(/You have no leases yet/)).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Browse the catalog' })).toHaveAttribute('href', '/leasing/catalog');
  });

  it('is in the main navigation', async () => {
    open([]);

    const nav = await screen.findByRole('navigation', { name: 'Main' });
    expect(within(nav).getByRole('link', { name: 'Leasing' })).toHaveAttribute('href', '/leasing');
  });

  it('shows the error when the list fails to load', async () => {
    open({ title: 'Down', detail: 'Leasing is unavailable.' }, 500);

    expect(await screen.findByRole('alert')).toHaveTextContent('Leasing is unavailable.');
  });
});
