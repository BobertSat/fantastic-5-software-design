import { screen, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { fakeApi } from '../../test/fakeApi';
import { loginResult, profile } from '../../test/fixtures';
import { audi, vehicles, vw } from '../../test/leasingFixtures';
import { renderApp, signedInAs } from '../../test/render';

afterEach(() => vi.unstubAllGlobals());

function open(body: unknown = vehicles, status = 200) {
  fakeApi({
    'GET /api/users/me': { status: 200, body: profile },
    'GET /api/leasing/vehicles': { status, body },
  });
  signedInAs(loginResult);
  renderApp('/leasing/catalog');
}

describe('SCR-11 vehicle catalog', () => {
  it('lists each car with its price, dealer and stock, and starts the builder with it', async () => {
    open();

    const car = await screen.findByRole('region', { name: audi.model });
    expect(within(car).getByText('€56,200.00')).toBeInTheDocument();
    expect(within(car).getByText(/Audi Vilnius/)).toBeInTheDocument();
    expect(within(car).getByText('In stock: 3')).toBeInTheDocument();
    expect(within(car).getByRole('link', { name: `Configure a lease for the ${audi.model}` })).toHaveAttribute(
      'href',
      `/leasing/new?vehicle=${audi.id}`,
    );
  });

  it("doesn't offer a car that is out of stock", async () => {
    open();

    const car = await screen.findByRole('region', { name: vw.model });
    expect(within(car).getByText('Not in stock')).toBeInTheDocument();
    expect(within(car).getByRole('button', { name: 'Configure lease' })).toBeDisabled();
    expect(within(car).queryByRole('link', { name: /Configure a lease/ })).not.toBeInTheDocument();
    // Its photo is greyed out and opens nothing.
    expect(within(car).getByRole('img', { name: `${vw.model} (not in stock)` })).toBeInTheDocument();
    expect(within(car).queryByRole('button', { name: /Show the photos/ })).not.toBeInTheDocument();
  });

  it('says so when the catalog is empty', async () => {
    open([]);
    expect(await screen.findByText('No cars are offered right now.')).toBeInTheDocument();
  });

  it('shows the error when the catalog fails to load', async () => {
    open({ title: 'Down', detail: 'The catalog is unavailable.' }, 500);
    expect(await screen.findByRole('alert')).toHaveTextContent('The catalog is unavailable.');
  });
});
