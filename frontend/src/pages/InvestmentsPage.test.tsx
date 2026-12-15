import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { AccountView } from '../api/types';
import { fakeApi, problem } from '../test/fakeApi';
import { assets, loginResult, orders, performance, portfolio, profile } from '../test/fixtures';
import { renderApp, signedInAs } from '../test/render';

afterEach(() => vi.unstubAllGlobals());

const routes = {
  'GET /api/users/me': { status: 200, body: profile },
  'GET /api/investments/portfolio': { status: 200, body: portfolio },
  'GET /api/investments/performance?days=30': { status: 200, body: performance },
  'GET /api/investments/orders?take=10': { status: 200, body: orders },
  'GET /api/investments/assets': { status: 200, body: assets },
};

// Two accounts you can trade with, and three you can't (USD, a shared vault's, a blocked one).
const accounts: AccountView[] = [
  { id: 'a1', iban: 'LT149999943148857045', currency: 'EUR', type: 'Individual', balance: 0, availableBalance: 0, status: 'Active' },
  { id: 'a2', iban: 'LT849999952368633908', currency: 'EUR', type: 'Individual', balance: 500, availableBalance: 500, status: 'Active' },
  { id: 'a3', iban: 'LT249999963790690441', currency: 'USD', type: 'Individual', balance: 900, availableBalance: 900, status: 'Active' },
  { id: 'a4', iban: 'LT119999911111111111', currency: 'EUR', type: 'Shared', balance: 900, availableBalance: 900, status: 'Active' },
  { id: 'a5', iban: 'LT229999922222222222', currency: 'EUR', type: 'Individual', balance: 900, availableBalance: 900, status: 'Blocked' },
];

function open(overrides: Parameters<typeof fakeApi>[0] = {}) {
  const calls = fakeApi({ ...routes, ...overrides });
  signedInAs(loginResult);
  renderApp('/investments');
  return calls;
}

describe('investments', () => {
  it('shows the portfolio, holdings with missing and old prices, the history and the orders', async () => {
    open();
    const p = await screen.findByRole('region', { name: 'Portfolio' });
    expect(await within(p).findAllByText('€90.00')).toHaveLength(2);
    expect(within(p).getByText('-€10.00 (-10.00%)')).toHaveClass('loss');
    expect(within(p).getByText(/Some prices are missing/)).toBeInTheDocument();
    expect(within(p).getByText('0.00112345')).toBeInTheDocument();
    expect(within(p).getByText('last known price')).toBeInTheDocument();
    expect(within(p).getAllByText('—')).toHaveLength(3);
    expect(within(p).getByText('cumulative round-ups').previousSibling).toHaveTextContent('€12.40');

    const history = screen.getByRole('region', { name: 'Last 30 days' });
    expect(await within(history).findByText('€5.00 (+5.50%)')).toHaveClass('gain');
    expect(within(history).getByRole('img', { name: /Portfolio value/ })).toBeInTheDocument();

    const latest = screen.getByRole('region', { name: 'Latest orders' });
    expect(await within(latest).findByText('Round-up')).toBeInTheDocument();
    expect(within(latest).getByText('Manual')).toBeInTheDocument();
  });

  it('can be reached from the navigation and links to the round-ups', async () => {
    fakeApi({ ...routes, 'GET /api/dashboard': { status: 503, body: { title: 'Down' } } });
    signedInAs(loginResult);
    renderApp('/');
    const user = userEvent.setup();
    // The menu group slides open first.
    await user.click(screen.getByRole('button', { name: 'Wealth' }));
    await user.click(screen.getByRole('link', { name: 'Investments' }));
    expect(await screen.findByRole('heading', { name: 'Investments', level: 1 })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Adjust allocation and round-ups' })).toHaveAttribute('href', '/investments/round-ups');
  });

  it('buys with a 2FA code and refreshes the portfolio and orders', async () => {
    let bought = false;
    const calls = open({
      'POST /api/investments/orders': () => {
        bought = true;
        return { status: 201, body: { id: 'o3', asset: 'SPY', amountEur: 12.5, priceEur: 500, units: 0.025, source: 'Manual', executedAt: '2026-12-06T11:00:00Z' } };
      },
      'GET /api/investments/orders?take=10': () => ({ status: 200, body: bought ? orders.slice(0, 1) : orders }),
    });
    const form = await screen.findByRole('form', { name: 'Invest' });
    const user = userEvent.setup();
    await user.selectOptions(within(form).getByLabelText('Asset'), 'SPY');
    await user.type(within(form).getByLabelText('Amount in EUR'), '12,5');
    await user.type(within(form).getByLabelText('Code from your authenticator app'), '123456');
    await user.click(within(form).getByRole('button', { name: 'Buy' }));

    expect(await within(form).findByRole('status')).toHaveTextContent('Bought 0.025 SPY for €12.50 at €500.00.');
    expect(calls.find((c) => c.method === 'POST')?.body).toEqual({ asset: 'SPY', amountEur: 12.5, totpCode: '123456' });
    expect(within(form).getByLabelText('Amount in EUR')).toHaveValue('');
    expect(calls.filter((c) => c.url === '/api/investments/portfolio')).toHaveLength(2);
    expect(await screen.findByText('Manual')).toBeInTheDocument();
    expect(screen.queryByText('Round-up')).not.toBeInTheDocument();
  });

  it('explains a wrong code and asks for a fresh one', async () => {
    open({ 'POST /api/investments/orders': problem(403, 'INVALID_TOTP') });
    const form = await screen.findByRole('form', { name: 'Invest' });
    const user = userEvent.setup();
    await user.type(within(form).getByLabelText('Amount in EUR'), '10');
    await user.type(within(form).getByLabelText('Code from your authenticator app'), '000000');
    await user.click(within(form).getByRole('button', { name: 'Buy' }));
    expect(await within(form).findByRole('alert')).toHaveTextContent('That code is not valid.');
    expect(within(form).getByLabelText('Code from your authenticator app')).toHaveValue('');
  });

  it('shows other buy errors from the API', async () => {
    open({ 'POST /api/investments/orders': { status: 422, body: { title: 'Business rule failed', detail: 'Not enough money on the account.', code: 'INSUFFICIENT_FUNDS' } } });
    const form = await screen.findByRole('form', { name: 'Invest' });
    const user = userEvent.setup();
    await user.type(within(form).getByLabelText('Amount in EUR'), '5000');
    await user.type(within(form).getByLabelText('Code from your authenticator app'), '123456');
    await user.click(within(form).getByRole('button', { name: 'Buy' }));
    expect(await within(form).findByRole('alert')).toHaveTextContent('Not enough money on the account.');
  });

  it('pauses buying when no price is available', async () => {
    open({ 'GET /api/investments/assets': { status: 200, body: assets.map((a) => ({ ...a, price: null })) } });
    expect(await screen.findByText(/buying is paused/)).toBeInTheDocument();
    expect(screen.queryByRole('form', { name: 'Invest' })).not.toBeInTheDocument();
  });

  it('shows empty states for a new investor', async () => {
    open({
      'GET /api/investments/portfolio': { status: 200, body: { ...portfolio, holdings: [] } },
      'GET /api/investments/orders?take=10': { status: 200, body: [] },
    });
    expect(await screen.findByText(/Nothing invested yet/)).toBeInTheDocument();
    expect(await screen.findByText('No orders yet.')).toBeInTheDocument();
  });

  it('sells some units with a 2FA code, shows the estimate and refreshes', async () => {
    let sold = false;
    const calls = open({
      'POST /api/investments/sales': () => {
        sold = true;
        return { status: 201, body: { id: 'o4', asset: 'BTC', side: 'Sell', amountEur: 40, priceEur: 80000, units: 0.0005, source: 'Manual', executedAt: '2026-12-06T12:00:00Z' } };
      },
      'GET /api/investments/orders?take=10': () => ({
        status: 200,
        body: sold ? [{ ...orders[0], id: 'o4', side: 'Sell' }] : orders,
      }),
    });
    const form = await screen.findByRole('form', { name: 'Sell' });
    const user = userEvent.setup();
    await user.type(within(form).getByLabelText('Units to sell'), '0,0005');
    expect(within(form).getByText(/About €40.00 at the current price/)).toBeInTheDocument();
    await user.type(within(form).getByLabelText('Code from your authenticator app'), '123456');
    await user.click(within(form).getByRole('button', { name: 'Sell' }));

    expect(await within(form).findByRole('status')).toHaveTextContent('Sold 0.0005 BTC for €40.00 at €80,000.00.');
    expect(calls.find((c) => c.url === '/api/investments/sales')?.body).toEqual({ asset: 'BTC', units: 0.0005, totpCode: '123456' });
    expect(within(form).getByLabelText('Units to sell')).toHaveValue('');
    expect(calls.filter((c) => c.url === '/api/investments/portfolio')).toHaveLength(2);
    const latest = screen.getByRole('region', { name: 'Latest orders' });
    expect(await within(latest).findByText('Sell')).toBeInTheDocument();
  });

  it('sells all of a holding and then has nothing left to sell', async () => {
    let sold = false;
    const calls = open({
      'GET /api/investments/portfolio': () => ({ status: 200, body: sold ? { ...portfolio, holdings: [] } : portfolio }),
      'POST /api/investments/sales': () => {
        sold = true;
        return { status: 201, body: { id: 'o5', asset: 'SPY', side: 'Sell', amountEur: 40, priceEur: 500, units: 0.08, source: 'Manual', executedAt: '2026-12-06T12:00:00Z' } };
      },
    });
    const form = await screen.findByRole('form', { name: 'Sell' });
    const user = userEvent.setup();
    await user.selectOptions(within(form).getByLabelText('Asset'), 'SPY');
    await user.click(within(form).getByLabelText('Sell all'));
    expect(within(form).getByLabelText('Units to sell')).toBeDisabled();
    expect(within(form).getByLabelText('Units to sell')).toHaveValue('0.08');
    // The SPY price is only a last known one, so no estimate is shown.
    expect(within(form).getByText(/Sold at the current price/)).toBeInTheDocument();
    await user.type(within(form).getByLabelText('Code from your authenticator app'), '123456');
    await user.click(within(form).getByRole('button', { name: 'Sell' }));

    const sell = screen.getByRole('region', { name: 'Sell' });
    expect(await within(sell).findByText('Nothing to sell yet.')).toBeInTheDocument();
    expect(within(sell).getByRole('status')).toHaveTextContent('Sold 0.08 SPY for €40.00');
    expect(calls.find((c) => c.url === '/api/investments/sales')?.body).toEqual({ asset: 'SPY', all: true, totpCode: '123456' });
  });

  it('explains a wrong sell code and shows other sell errors', async () => {
    let attempt = 0;
    open({
      'POST /api/investments/sales': () =>
        ++attempt === 1
          ? problem(403, 'INVALID_TOTP')
          : { status: 422, body: { title: 'Business rule failed', detail: 'You own only 0.00112345 BTC.', code: 'INSUFFICIENT_UNITS' } },
    });
    const form = await screen.findByRole('form', { name: 'Sell' });
    const user = userEvent.setup();
    await user.type(within(form).getByLabelText('Units to sell'), '1');
    await user.type(within(form).getByLabelText('Code from your authenticator app'), '000000');
    await user.click(within(form).getByRole('button', { name: 'Sell' }));
    expect(await within(form).findByRole('alert')).toHaveTextContent('That code is not valid.');
    expect(within(form).getByLabelText('Code from your authenticator app')).toHaveValue('');

    await user.type(within(form).getByLabelText('Code from your authenticator app'), '123456');
    await user.click(within(form).getByRole('button', { name: 'Sell' }));
    expect(await within(form).findByText('You own only 0.00112345 BTC.')).toBeInTheDocument();
  });

  it('pays from the EUR account with the most money, or the one you choose', async () => {
    const calls = open({
      'GET /api/accounts': { status: 200, body: accounts },
      'POST /api/investments/orders': { status: 201, body: { id: 'o3', asset: 'BTC', amountEur: 10, priceEur: 80000, units: 0.000125, source: 'Manual', executedAt: '2026-12-06T11:00:00Z' } },
    });
    const form = await screen.findByRole('form', { name: 'Invest' });
    const payFrom = await within(form).findByLabelText('Pay from');
    // Only the active individual EUR accounts, with what you can spend.
    expect(within(payFrom).getAllByRole('option').map((o) => o.textContent)).toEqual([
      'LT14 9999 9431 4885 7045 – €0.00',
      'LT84 9999 9523 6863 3908 – €500.00',
    ]);
    expect(payFrom).toHaveValue('a2');

    const user = userEvent.setup();
    await user.type(within(form).getByLabelText('Amount in EUR'), '10');
    await user.type(within(form).getByLabelText('Code from your authenticator app'), '123456');
    await user.click(within(form).getByRole('button', { name: 'Buy' }));
    await within(form).findByRole('status');
    expect(calls.filter((c) => c.method === 'POST').at(-1)?.body).toEqual({ asset: 'BTC', amountEur: 10, totpCode: '123456', accountId: 'a2' });
    // The balances are loaded again after the trade.
    expect(calls.filter((c) => c.url === '/api/accounts')).toHaveLength(2);

    await user.selectOptions(payFrom, 'a1');
    await user.type(within(form).getByLabelText('Amount in EUR'), '10');
    await user.type(within(form).getByLabelText('Code from your authenticator app'), '654321');
    await user.click(within(form).getByRole('button', { name: 'Buy' }));
    await vi.waitFor(() => expect(calls.filter((c) => c.method === 'POST')).toHaveLength(2));
    expect(calls.filter((c) => c.method === 'POST').at(-1)?.body).toEqual({ asset: 'BTC', amountEur: 10, totpCode: '654321', accountId: 'a1' });
  });

  it('pays a sale out to the first EUR account, or the one you choose', async () => {
    const calls = open({
      'GET /api/accounts': { status: 200, body: accounts },
      'POST /api/investments/sales': { status: 201, body: { id: 'o4', asset: 'BTC', side: 'Sell', amountEur: 40, priceEur: 80000, units: 0.0005, source: 'Manual', executedAt: '2026-12-06T12:00:00Z' } },
    });
    const form = await screen.findByRole('form', { name: 'Sell' });
    const payOut = await within(form).findByLabelText('Pay out to');
    expect(payOut).toHaveValue('a1');

    const user = userEvent.setup();
    await user.selectOptions(payOut, 'a2');
    await user.type(within(form).getByLabelText('Units to sell'), '0,0005');
    await user.type(within(form).getByLabelText('Code from your authenticator app'), '123456');
    await user.click(within(form).getByRole('button', { name: 'Sell' }));
    await within(form).findByRole('status');
    expect(calls.find((c) => c.url === '/api/investments/sales')?.body).toEqual({ asset: 'BTC', units: 0.0005, totpCode: '123456', accountId: 'a2' });
  });

  it('leaves the account to the API when you have none to choose', async () => {
    open({ 'GET /api/accounts': { status: 200, body: accounts.slice(2) } });
    const form = await screen.findByRole('form', { name: 'Invest' });
    await screen.findByRole('form', { name: 'Sell' });
    expect(within(form).queryByLabelText('Pay from')).not.toBeInTheDocument();
  });

  it('checks the amount and the units before using up the code', async () => {
    const calls = open();
    const user = userEvent.setup();
    const buy = await screen.findByRole('form', { name: 'Invest' });
    await user.type(within(buy).getByLabelText('Amount in EUR'), 'LT');
    await user.type(within(buy).getByLabelText('Code from your authenticator app'), '123456');
    await user.click(within(buy).getByRole('button', { name: 'Buy' }));
    expect(within(buy).getByRole('alert')).toHaveTextContent('Enter an amount above 0 with at most 2 decimals');
    expect(within(buy).getByLabelText('Code from your authenticator app')).toHaveValue('123456');

    const sell = await screen.findByRole('form', { name: 'Sell' });
    for (const bad of ['abc', '0', '0.00000000001']) {
      await user.clear(within(sell).getByLabelText('Units to sell'));
      await user.type(within(sell).getByLabelText('Units to sell'), bad);
      await user.type(within(sell).getByLabelText('Code from your authenticator app'), '123456');
      await user.click(within(sell).getByRole('button', { name: 'Sell' }));
      expect(within(sell).getByRole('alert')).toHaveTextContent('Enter the units to sell as a number greater than 0');
      await user.clear(within(sell).getByLabelText('Code from your authenticator app'));
    }
    expect(calls.some((c) => c.method === 'POST')).toBe(false);
  });

  it('keeps the other sections when one call fails', async () => {
    open({ 'GET /api/investments/portfolio': { status: 500, body: { title: 'Server error' } } });
    const p = screen.getByRole('region', { name: 'Portfolio' });
    expect(await within(p).findByRole('alert')).toHaveTextContent('Server error');
    expect(await screen.findByRole('form', { name: 'Invest' })).toBeInTheDocument();
  });
});
