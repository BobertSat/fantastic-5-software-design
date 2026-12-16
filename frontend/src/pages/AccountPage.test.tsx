import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, Route, Routes, useNavigate } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { TransactionView } from '../api/types';
import { fakeApi, problem } from '../test/fakeApi';
import { dashboard, loginResult, profile } from '../test/fixtures';
import { renderApp, signedInAs } from '../test/render';
import { AccountPage } from './AccountPage';

afterEach(() => vi.unstubAllGlobals());

const [account, blocked] = dashboard.accounts!.accounts;

// Newest first, like the API with newestFirst=true.
const transactions: TransactionView[] = [
  { id: 't3', accountId: 'a1', type: 'CardPayment', amount: -2.4, currency: 'EUR', description: 'Caffeine Roasters Vilnius', counterpartyIban: null, reference: 'p1', createdAt: '2026-12-03T08:00:00Z' },
  { id: 't2', accountId: 'a1', type: 'Transfer', amount: -25.5, currency: 'EUR', description: 'Transfer to DE89370400440532013000', counterpartyIban: 'DE89370400440532013000', reference: 'x1', createdAt: '2026-12-02T08:00:00Z' },
  { id: 't1', accountId: 'a1', type: 'Deposit', amount: 500, currency: 'EUR', description: 'Deposit', counterpartyIban: null, reference: null, createdAt: '2026-12-01T08:00:00Z' },
];

function open(overrides: Parameters<typeof fakeApi>[0] = {}, path = '/accounts/a1') {
  fakeApi({
    'GET /api/users/me': { status: 200, body: profile },
    'GET /api/accounts': { status: 200, body: dashboard.accounts!.accounts },
    'GET /api/accounts/a1': { status: 200, body: account },
    'GET /api/accounts/a1/transactions?take=50&newestFirst=true': { status: 200, body: transactions },
    ...overrides,
  });
  signedInAs(loginResult);
  renderApp(path);
}

describe('account', () => {
  it('shows the account and its transactions, newest first', async () => {
    open();
    const details = screen.getByRole('region', { name: 'Details' });
    expect(await within(details).findByText('LT12 1000 0111 0100 1000')).toBeInTheDocument();
    expect(details).toHaveTextContent(/1,000\.50/);
    expect(details).toHaveTextContent(/950\.00/);

    const list = screen.getByRole('region', { name: 'Transactions' });
    const rows = await within(list).findAllByRole('row');
    expect(rows).toHaveLength(4);
    expect(rows[1]).toHaveTextContent('Card payment');
    expect(rows[1]).toHaveTextContent('Caffeine Roasters Vilnius');
    expect(rows[1]).toHaveTextContent(/-€2\.40/);
    expect(rows[2]).toHaveTextContent('Transfer to DE89370400440532013000');
    expect(rows[2]).toHaveTextContent(/-€25\.50/);
    expect(rows[3]).toHaveTextContent('Deposit');
    expect(rows[3]).toHaveTextContent(/€500\.00/);
  });

  it('shows the status of an account that is not active', async () => {
    open({ 'GET /api/accounts/a2': { status: 200, body: blocked }, 'GET /api/accounts/a2/transactions?take=50&newestFirst=true': { status: 200, body: [] } }, '/accounts/a2');
    const details = screen.getByRole('region', { name: 'Details' });
    expect(await within(details).findByText('Blocked')).toBeInTheDocument();
    expect(await screen.findByText('No transactions yet.')).toBeInTheDocument();
  });

  it('shows the error for an account that is not mine', async () => {
    const forbidden = problem(403, 'FORBIDDEN', 'This account is not yours.');
    open({ 'GET /api/accounts/a1': forbidden, 'GET /api/accounts/a1/transactions?take=50&newestFirst=true': forbidden });
    expect(await within(screen.getByRole('region', { name: 'Details' })).findByRole('alert')).toHaveTextContent('This account is not yours.');
    expect(await within(screen.getByRole('region', { name: 'Transactions' })).findByRole('alert')).toHaveTextContent('This account is not yours.');
  });

  it('loads the other account when only the id in the address changes (back/forward)', async () => {
    fakeApi({
      'GET /api/accounts/a1': { status: 200, body: account },
      'GET /api/accounts/a1/transactions?take=50&newestFirst=true': { status: 200, body: transactions },
      'GET /api/accounts/a2': { status: 200, body: blocked },
      'GET /api/accounts/a2/transactions?take=50&newestFirst=true': { status: 200, body: [] },
    });
    function GoToA2() {
      const navigate = useNavigate();
      return <button onClick={() => navigate('/accounts/a2')}>a2</button>;
    }
    render(
      <MemoryRouter initialEntries={['/accounts/a1']}>
        <GoToA2 />
        <Routes>
          <Route path="/accounts/:id" element={<AccountPage />} />
        </Routes>
      </MemoryRouter>,
    );
    expect(await screen.findByText('LT12 1000 0111 0100 1000')).toBeInTheDocument();

    await userEvent.setup().click(screen.getByRole('button', { name: 'a2' }));

    expect(await screen.findByText('LT60 1010 0123 4567 8901')).toBeInTheDocument();
    expect(await screen.findByText('No transactions yet.')).toBeInTheDocument();
  });

  it('is opened from the accounts list', async () => {
    open({}, '/accounts');
    await userEvent.setup().click(await screen.findByRole('link', { name: 'LT12 1000 0111 0100 1000' }));
    expect(await screen.findByRole('heading', { name: 'Account' })).toBeInTheDocument();
    await userEvent.setup().click(screen.getByRole('link', { name: 'Back to my accounts' }));
    expect(await screen.findByRole('heading', { name: 'Accounts' })).toBeInTheDocument();
  });
});
