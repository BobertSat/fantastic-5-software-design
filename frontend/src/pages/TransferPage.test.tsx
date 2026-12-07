import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { AccountView } from '../api/types';
import { fakeApi, problem } from '../test/fakeApi';
import { dashboard, loginResult, profile } from '../test/fixtures';
import { renderApp, signedInAs } from '../test/render';

afterEach(() => vi.unstubAllGlobals());

const usd: AccountView = { id: 'a3', iban: 'LT701010012345678902', currency: 'USD', type: 'Individual', balance: 80, availableBalance: 80, status: 'Active' };
const vault: AccountView = { id: 'v1', iban: 'LT801010012345678903', currency: 'EUR', type: 'Group', balance: 300, availableBalance: 300, status: 'Active' };
// a1 is active, a2 is blocked (fixtures).
const accounts = [vault, ...dashboard.accounts!.accounts, usd];

function open(overrides: Parameters<typeof fakeApi>[0] = {}) {
  const calls = fakeApi({
    'GET /api/users/me': { status: 200, body: profile },
    'GET /api/accounts': { status: 200, body: accounts },
    ...overrides,
  });
  signedInAs(loginResult);
  renderApp('/transfers/new');
  return calls;
}

async function fill(form: HTMLElement, values: { from?: string; to: string; amount: string; code: string }) {
  const user = userEvent.setup();
  if (values.from) {
    await user.selectOptions(within(form).getByLabelText('From'), values.from);
  }
  await user.type(within(form).getByLabelText('Recipient IBAN'), values.to);
  await user.type(within(form).getByLabelText(/^Amount in/), values.amount);
  await user.type(within(form).getByLabelText('Code from your authenticator app'), values.code);
  await user.click(within(form).getByRole('button', { name: 'Send' }));
}

describe('transfer', () => {
  it('lists only my active, non-vault accounts to send from, with the available balance', async () => {
    open();
    const form = await screen.findByRole('form', { name: 'New transfer' });
    const options = within(form).getAllByRole('option').map((o) => o.textContent);
    expect(options).toHaveLength(2);
    expect(options[0]).toMatch(/^LT12 1000 0111 0100 1000 – €950\.00$/);
    expect(options[1]).toMatch(/^LT70 1010 0123 4567 8902/);
    expect(within(form).getByLabelText('Amount in EUR')).toBeInTheDocument();
  });

  it('sends a transfer in the account currency with the code, then asks for a fresh code', async () => {
    const calls = open({ 'POST /api/accounts/a3/transfers': { status: 200, body: { transferId: 'tr-1', status: 'completed' } } });
    const form = await screen.findByRole('form', { name: 'New transfer' });
    await fill(form, { from: 'a3', to: 'de89 3704 0044 0532 0130 00', amount: '25,50', code: '123456' });

    const status = await within(form).findByRole('status');
    expect(status).toHaveTextContent('Sent US$25.50 to DE89 3704 0044 0532 0130 00. Transfer tr-1 is completed.');
    expect(within(status).getByRole('link', { name: 'View in the account' })).toHaveAttribute('href', '/accounts/a3');
    expect(calls.find((c) => c.method === 'POST')?.body).toEqual({ toIban: 'DE89370400440532013000', amount: 25.5, currency: 'USD', totpCode: '123456' });
    expect(within(form).getByLabelText('Recipient IBAN')).toHaveValue('');
    expect(within(form).getByLabelText('Code from your authenticator app')).toHaveValue('');
    expect(calls.filter((c) => c.url === '/api/accounts')).toHaveLength(2);
  });

  it('shows the API error and clears the used code', async () => {
    open({ 'POST /api/accounts/a1/transfers': problem(403, 'TRANSFER_FORBIDDEN', 'Invalid TOTP code.') });
    const form = await screen.findByRole('form', { name: 'New transfer' });
    await fill(form, { to: 'DE89370400440532013000', amount: '10', code: '000000' });

    expect(await within(form).findByRole('alert')).toHaveTextContent('Invalid TOTP code.');
    expect(within(form).getByLabelText('Recipient IBAN')).toHaveValue('DE89370400440532013000');
    expect(within(form).getByLabelText('Code from your authenticator app')).toHaveValue('');
  });

  it('says so when there is no account to send from', async () => {
    open({ 'GET /api/accounts': { status: 200, body: [vault, dashboard.accounts!.accounts[1]] } });
    expect(await screen.findByText('You have no active account to send from.')).toBeInTheDocument();
  });

  it.each(['1 000', '1.234,56', '12abc', '0', '-5', '2.345'])('refuses the amount "%s" without calling the API and keeps the code', async (amount) => {
    const calls = open();
    const form = await screen.findByRole('form', { name: 'New transfer' });
    await fill(form, { to: 'DE89370400440532013000', amount, code: '123456' });

    expect(await within(form).findByRole('alert')).toHaveTextContent('Enter an amount above 0 with at most 2 decimals, e.g. 25.50.');
    expect(calls.some((c) => c.method === 'POST')).toBe(false);
    expect(within(form).getByLabelText('Code from your authenticator app')).toHaveValue('123456');
  });
});
