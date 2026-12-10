import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { fakeApi, problem } from '../../test/fakeApi';
import { loginResult, profile } from '../../test/fixtures';
import { audi, checking, draft, usdAccount, vaultAccount, vehicles, vw } from '../../test/leasingFixtures';
import { renderApp, signedInAs } from '../../test/render';

afterEach(() => vi.unstubAllGlobals());

type Routes = Parameters<typeof fakeApi>[0];

function open(overrides: Routes = {}, vehicleId = audi.id) {
  const calls = fakeApi({
    'GET /api/users/me': { status: 200, body: profile },
    'GET /api/leasing/vehicles': { status: 200, body: vehicles },
    'GET /api/accounts': { status: 200, body: [vaultAccount, usdAccount, checking] },
    ...overrides,
  });
  signedInAs(loginResult);
  renderApp(`/leasing/new?vehicle=${vehicleId}`);
  return calls;
}

const creates = (calls: ReturnType<typeof fakeApi>) => calls.filter((c) => c.method === 'POST' && c.url === '/api/leasing');

describe('SCR-12 leasing builder', () => {
  it('starts from the spec defaults with 10% down and offers only own active EUR accounts', async () => {
    open();

    const form = await screen.findByRole('form', { name: 'Configure the lease' });
    expect(within(form).getByRole('heading', { name: audi.model })).toBeInTheDocument();
    expect(within(form).getByText(/VIN WAUZZZF40RA000001/)).toBeInTheDocument();
    expect(within(form).getByLabelText('36 months')).toBeChecked();
    expect(within(form).getByLabelText('20,000 km')).toBeChecked();
    expect(within(form).getByLabelText('Full Kasko')).toBeChecked();
    expect(within(form).getByLabelText('Down payment (EUR)')).toHaveValue('5620.00');
    const account = within(form).getByLabelText('Pay from account');
    expect(within(account).getAllByRole('option').map((o) => o.getAttribute('value'))).toEqual([checking.id]);
  });

  it('builds the quote with the chosen configuration and opens it (SCR-13)', async () => {
    const calls = open({ 'POST /api/leasing': { status: 201, body: draft }, [`GET /api/leasing/${draft.id}`]: { status: 200, body: draft } });
    const user = userEvent.setup();
    const form = await screen.findByRole('form', { name: 'Configure the lease' });
    await user.click(within(form).getByLabelText('48 months'));
    await user.click(within(form).getByLabelText('30,000 km'));
    await user.click(within(form).getByLabelText('Franchise'));
    await user.click(within(form).getByLabelText('Extended warranty'));
    await user.click(within(form).getByLabelText('Travel coverage'));
    await user.clear(within(form).getByLabelText('Down payment (EUR)'));
    await user.type(within(form).getByLabelText('Down payment (EUR)'), '3000,50');

    await user.click(within(form).getByRole('button', { name: 'Build and review the quote' }));

    await vi.waitFor(() => expect(creates(calls)).toHaveLength(1));
    expect(creates(calls)[0].body).toEqual({
      vehicleId: audi.id,
      accountId: checking.id,
      termMonths: 48,
      annualKm: 30000,
      downPayment: 3000.5,
      insurance: 'Franchise',
      extendedWarranty: true,
      travelCoverage: true,
    });
    expect(await screen.findByRole('region', { name: 'Your quote' })).toBeInTheDocument();
  });

  it("shows the builder's errors next to their fields", async () => {
    open({
      'POST /api/leasing': {
        status: 400,
        body: {
          title: 'Invalid',
          code: 'LEASING_VALIDATION',
          errors: {
            downPayment: ['Down payment must be between 0 and 28100.00 (vehicle price minus residual value).'],
            termMonths: ['Must be one of 24, 36 months.'],
          },
        },
      },
    });
    const user = userEvent.setup();
    const form = await screen.findByRole('form', { name: 'Configure the lease' });

    await user.click(within(form).getByRole('button', { name: 'Build and review the quote' }));

    expect(await within(form).findByRole('alert')).toHaveTextContent('Please correct the marked fields.');
    expect(within(form).getByLabelText('Down payment (EUR)')).toHaveAttribute('aria-invalid', 'true');
    expect(within(form).getByText(/vehicle price minus residual value/)).toBeInTheDocument();
    expect(within(form).getByText('Must be one of 24, 36 months.')).toBeInTheDocument();
  });

  it('refuses a down payment that is not an amount, without calling the API', async () => {
    const calls = open();
    const user = userEvent.setup();
    const form = await screen.findByRole('form', { name: 'Configure the lease' });
    await user.clear(within(form).getByLabelText('Down payment (EUR)'));
    await user.type(within(form).getByLabelText('Down payment (EUR)'), '-5');

    await user.click(within(form).getByRole('button', { name: 'Build and review the quote' }));

    expect(within(form).getByText(/Enter an amount of 0 or more/)).toBeInTheDocument();
    expect(creates(calls)).toHaveLength(0);
  });

  it('turns a refusal code into a readable message', async () => {
    open({ 'POST /api/leasing': problem(422, 'KYC_INCOMPLETE') });
    const user = userEvent.setup();
    const form = await screen.findByRole('form', { name: 'Configure the lease' });

    await user.click(within(form).getByRole('button', { name: 'Build and review the quote' }));

    expect(await within(form).findByRole('alert')).toHaveTextContent('Finish verifying your identity before applying for a lease.');
  });

  it('cancels back to the catalog without creating anything', async () => {
    const calls = open();
    const form = await screen.findByRole('form', { name: 'Configure the lease' });

    expect(within(form).getByRole('link', { name: 'Cancel' })).toHaveAttribute('href', '/leasing/catalog');
    expect(creates(calls)).toHaveLength(0);
  });

  it('needs an own EUR account before it can build', async () => {
    open({ 'GET /api/accounts': { status: 200, body: [vaultAccount, usdAccount] } });
    const form = await screen.findByRole('form', { name: 'Configure the lease' });

    expect(await within(form).findByText('You need an active EUR account of your own first.')).toBeInTheDocument();
    expect(within(form).getByRole('button', { name: 'Build and review the quote' })).toBeDisabled();
  });

  it('explains a car that is out of stock instead of the form', async () => {
    open({}, vw.id);
    expect(await screen.findByText(/The Volkswagen ID.4 is not in stock right now/)).toBeInTheDocument();
    expect(screen.queryByRole('form', { name: 'Configure the lease' })).not.toBeInTheDocument();
  });

  it('explains an unknown car', async () => {
    open({}, 'no-such-car');
    expect(await screen.findByText(/This car isn't in the catalog/)).toBeInTheDocument();
  });
});
