import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { AccountView } from '../api/types';
import { fakeApi, problem } from '../test/fakeApi';
import { dashboard, loginResult, profile } from '../test/fixtures';
import { renderApp, signedInAs } from '../test/render';

afterEach(() => vi.unstubAllGlobals());

const accounts = dashboard.accounts!.accounts;
const usd: AccountView = { id: 'a3', iban: 'LT701010012345678902', currency: 'USD', type: 'Current', balance: 0, availableBalance: 0, status: 'Active' };

function open(overrides: Parameters<typeof fakeApi>[0] = {}) {
  const calls = fakeApi({
    'GET /api/users/me': { status: 200, body: profile },
    'GET /api/accounts': { status: 200, body: accounts },
    ...overrides,
  });
  signedInAs(loginResult);
  renderApp('/accounts');
  return calls;
}

describe('accounts', () => {
  it('lists my accounts with IBAN, currency and balances', async () => {
    open();
    const list = screen.getByRole('region', { name: 'My accounts' });
    expect(await within(list).findByText('LT12 1000 0111 0100 1000')).toBeInTheDocument();
    const rows = within(list).getAllByRole('row');
    expect(rows).toHaveLength(3);
    expect(rows[1]).toHaveTextContent('EUR');
    expect(rows[1]).toHaveTextContent(/1,000\.50/);
    expect(rows[1]).toHaveTextContent(/950\.00/);
    expect(within(rows[2]).getByText('Blocked')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Accounts' })).toHaveAttribute('aria-current', 'page');
  });

  it('says so when there are no accounts', async () => {
    open({ 'GET /api/accounts': { status: 200, body: [] } });
    expect(await screen.findByText('You have no accounts yet.')).toBeInTheDocument();
  });

  it('opens a USD account and shows it in the list', async () => {
    let list = accounts;
    const calls = open({
      'GET /api/accounts': () => ({ status: 200, body: list }),
      'POST /api/accounts': () => {
        list = [...accounts, usd];
        return { status: 201, body: usd };
      },
    });
    const form = await screen.findByRole('form', { name: 'Open an account' });
    expect(within(form).getAllByRole('option').map((o) => o.textContent)).toEqual(['EUR', 'USD', 'GBP']);
    const user = userEvent.setup();
    await user.selectOptions(within(form).getByLabelText('Currency'), 'USD');
    await user.click(within(form).getByRole('button', { name: 'Open account' }));

    expect(await within(form).findByRole('status')).toHaveTextContent('Your USD account LT70 1010 0123 4567 8902 is open.');
    expect(calls.find((c) => c.method === 'POST')?.body).toEqual({ currency: 'USD' });
    expect(await screen.findByRole('link', { name: 'LT70 1010 0123 4567 8902' })).toHaveAttribute('href', '/accounts/a3');
  });

  it('shows why an account cannot be opened', async () => {
    open({ 'POST /api/accounts': problem(422, 'KYC_NOT_VERIFIED', 'Your identity is not verified yet.') });
    const form = await screen.findByRole('form', { name: 'Open an account' });
    await userEvent.setup().click(within(form).getByRole('button', { name: 'Open account' }));
    expect(await within(form).findByRole('alert')).toHaveTextContent('Your identity is not verified yet.');
  });

  it('shows an error when the accounts cannot be loaded', async () => {
    open({ 'GET /api/accounts': problem(500, 'INTERNAL', 'Something went wrong.') });
    const list = screen.getByRole('region', { name: 'My accounts' });
    expect(await within(list).findByText('Something went wrong.')).toBeInTheDocument();
  });
});
