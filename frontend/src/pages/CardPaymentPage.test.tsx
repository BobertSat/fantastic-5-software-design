import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { AccountView, CardView } from '../api/types';
import { fakeApi, problem } from '../test/fakeApi';
import { dashboard, loginResult, profile } from '../test/fixtures';
import { renderApp, signedInAs } from '../test/render';

afterEach(() => vi.unstubAllGlobals());

const usd: AccountView = { id: 'a3', iban: 'LT701010012345678902', currency: 'USD', type: 'Current', balance: 80, availableBalance: 80, status: 'Active' };
const card = (id: string, accountId: string, maskedNumber: string, status = 'Active'): CardView => ({
  id, accountId, type: 'Virtual', status, maskedNumber, holderName: 'ONA TESTAITE', expiryDate: '2029-12-31',
  dailyLimit: 1500, spentToday: 0, hasPin: false, createdAt: '2026-12-06T10:00:00Z',
});
const cards = [card('c1', 'a1', '****4421'), card('c2', 'a3', '****7788'), card('c3', 'a1', '****0001', 'Frozen')];
const receipt = { transactionId: 'tx-1', merchant: 'Caffeine Roasters Vilnius', amount: 2.4, roundUpAmount: 0.6, totalCharged: 2.4, currency: 'EUR' };

function open(overrides: Parameters<typeof fakeApi>[0] = {}) {
  const calls = fakeApi({
    'GET /api/users/me': { status: 200, body: profile },
    'GET /api/cards': { status: 200, body: cards },
    'GET /api/accounts': { status: 200, body: [...dashboard.accounts!.accounts, usd] },
    ...overrides,
  });
  signedInAs(loginResult);
  renderApp('/card-payment');
  return calls;
}

async function pay(form: HTMLElement, merchant: string, amount: string) {
  const user = userEvent.setup();
  await user.type(within(form).getByLabelText('Merchant'), merchant);
  await user.type(within(form).getByLabelText(/^Amount in/), amount);
  await user.click(within(form).getByRole('button', { name: 'Pay' }));
}

describe('card payment', () => {
  it('does not offer a cancelled card, only active and frozen ones', async () => {
    open({ 'GET /api/cards': { status: 200, body: [...cards, card('c4', 'a1', '****9999', 'Cancelled')] } });
    const form = await screen.findByRole('form', { name: 'Pay by card' });
    expect(within(form).getAllByRole('option').map((o) => o.textContent)).toEqual(['Virtual ****4421', 'Virtual ****7788', 'Virtual ****0001 (Frozen)']);
  });

  it('lists my cards, with the status of a card that is not active, and the currency of the card account', async () => {
    open();
    const form = await screen.findByRole('form', { name: 'Pay by card' });
    expect(within(form).getAllByRole('option').map((o) => o.textContent)).toEqual(['Virtual ****4421', 'Virtual ****7788', 'Virtual ****0001 (Frozen)']);
    expect(within(form).getByLabelText('Amount in EUR')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Card payment' })).toHaveAttribute('aria-current', 'page');
    await userEvent.setup().selectOptions(within(form).getByLabelText('Card'), 'c2');
    expect(within(form).getByLabelText('Amount in USD')).toBeInTheDocument();
  });

  it('pays and shows the SCR-22 receipt with links to the ledger and the portfolio', async () => {
    const calls = open({ 'POST /api/cards/c1/payments': { status: 200, body: receipt } });
    await pay(await screen.findByRole('form', { name: 'Pay by card' }), 'Caffeine Roasters Vilnius', '2,40');

    const table = await screen.findByRole('table', { name: 'Receipt' });
    const rows = within(table).getAllByRole('row').map((r) => r.textContent);
    expect(rows).toEqual(['MerchantCaffeine Roasters Vilnius', 'Base amount€2.40', 'Round-up+€0.60', 'Total charged€2.40']);
    expect(calls.find((c) => c.method === 'POST')?.body).toEqual({ amount: 2.4, currency: 'EUR', merchant: 'Caffeine Roasters Vilnius' });
    expect(screen.getByRole('heading', { name: 'Payment successful' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'View in Ledger' })).toHaveAttribute('href', '/accounts/a1');
    expect(screen.getByRole('link', { name: 'Go to Portfolio' })).toHaveAttribute('href', '/investments');

    await userEvent.setup().click(screen.getByRole('button', { name: 'New payment' }));
    expect(await screen.findByRole('form', { name: 'Pay by card' })).toBeInTheDocument();
  });

  it('shows why the payment was refused', async () => {
    open({ 'POST /api/cards/c3/payments': problem(409, 'CARD_FROZEN', 'Card payment refused') });
    const form = await screen.findByRole('form', { name: 'Pay by card' });
    await userEvent.setup().selectOptions(within(form).getByLabelText('Card'), 'c3');
    await pay(form, 'Shop', '5');
    expect(await within(form).findByRole('alert')).toHaveTextContent('Card payment refused');
    expect(within(form).getByRole('button', { name: 'Pay' })).toBeEnabled();
  });

  it.each(['1,000.50', '1 000', 'abc', '0', '-5', '2.345'])('refuses the amount "%s" without calling the API', async (amount) => {
    const calls = open();
    const form = await screen.findByRole('form', { name: 'Pay by card' });
    await pay(form, 'Shop', amount);

    expect(await within(form).findByRole('alert')).toHaveTextContent('Enter an amount above 0 with at most 2 decimals, e.g. 25.50.');
    expect(calls.some((c) => c.method === 'POST')).toBe(false);
  });

  it("doesn't guess a currency when the card's account is not in my accounts", async () => {
    open({ 'GET /api/cards': { status: 200, body: [card('c9', 'gone', '****9999')] } });
    const form = await screen.findByRole('form', { name: 'Pay by card' });

    expect(within(form).getByRole('alert')).toHaveTextContent("The card's currency is unknown, because its account wasn't found.");
    expect(within(form).getByLabelText('Amount')).toBeInTheDocument();
    expect(within(form).getByRole('button', { name: 'Pay' })).toBeDisabled();
  });

  it('still shows the form when my accounts cannot be loaded, but without paying', async () => {
    open({ 'GET /api/accounts': problem(500, 'INTERNAL', 'Something went wrong.') });
    const form = await screen.findByRole('form', { name: 'Pay by card' });

    expect(within(form).getAllByRole('option')).toHaveLength(3);
    expect(await within(form).findByRole('alert')).toHaveTextContent(
      "The card's currency is unknown, because your accounts couldn't be loaded: Something went wrong.",
    );
    expect(within(form).getByRole('button', { name: 'Pay' })).toBeDisabled();
  });

  it('says so when I have no card', async () => {
    open({ 'GET /api/cards': { status: 200, body: [] } });
    expect(await screen.findByText('You have no card yet.')).toBeInTheDocument();
  });

  it('shows an error when the cards cannot be loaded', async () => {
    open({ 'GET /api/cards': problem(500, 'INTERNAL', 'Something went wrong.') });
    expect(await screen.findByRole('alert')).toHaveTextContent('Something went wrong.');
  });
});
