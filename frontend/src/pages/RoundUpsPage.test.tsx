import { fireEvent, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { AccountView, RoundUpView } from '../api/types';
import { fakeApi, problem } from '../test/fakeApi';
import { assets, loginResult, profile, roundUpSettings } from '../test/fixtures';
import { renderApp, signedInAs } from '../test/render';

afterEach(() => vi.unstubAllGlobals());

const roundUps: RoundUpView[] = [
  {
    transactionId: 't1',
    roundedAmountEur: 0.6,
    amountEur: 1.2,
    status: 'Completed',
    reasonCode: null,
    createdAt: '2026-12-05T08:00:00Z',
    orders: [
      { asset: 'BTC', units: 0.0000075, priceEur: 80000, amountEur: 0.6 },
      { asset: 'SPY', units: 0.0012, priceEur: 500, amountEur: 0.6 },
    ],
  },
  { transactionId: 't2', roundedAmountEur: 0.3, amountEur: 0.6, status: 'Skipped', reasonCode: 'INSUFFICIENT_FUNDS', createdAt: '2026-12-04T08:00:00Z', orders: [] },
  { transactionId: 't3', roundedAmountEur: 0.1, amountEur: 0.2, status: 'Failed', reasonCode: 'SOMETHING_NEW', createdAt: '2026-12-03T08:00:00Z', orders: [] },
  { transactionId: 't4', roundedAmountEur: 0.5, amountEur: 1, status: 'Charged', reasonCode: null, createdAt: '2026-12-02T08:00:00Z', orders: [] },
];

const routes = {
  'GET /api/users/me': { status: 200, body: profile },
  'GET /api/investments/round-up-settings': { status: 200, body: roundUpSettings },
  'GET /api/investments/assets': { status: 200, body: assets },
  'GET /api/investments/round-ups?take=20': { status: 200, body: roundUps },
};

function open(overrides: Parameters<typeof fakeApi>[0] = {}) {
  const calls = fakeApi({ ...routes, ...overrides });
  signedInAs(loginResult);
  renderApp('/investments/round-ups');
  return calls;
}

describe('round-ups', () => {
  it('shows the current settings and the history with readable reasons', async () => {
    open();
    const form = await screen.findByRole('form', { name: 'Round-up settings' });
    expect(within(form).getByLabelText(/Round up my card payments/)).not.toBeChecked();
    // A slider over the range the API allows.
    const slider = within(form).getByRole('slider', { name: 'Multiplier' });
    expect(slider).toHaveValue('1');
    expect(slider).toHaveAttribute('min', '1');
    expect(slider).toHaveAttribute('max', '3');
    expect(within(form).getByLabelText('Bitcoin percent')).toHaveValue('100');
    expect(within(form).getByLabelText('S&P 500 ETF percent')).toHaveValue('');
    expect(within(form).getByText('Total: 100%')).toBeInTheDocument();

    const history = screen.getByRole('region', { name: 'History' });
    expect(await within(history).findByText('Invested')).toBeInTheDocument();
    expect(within(history).getByText(': not enough money')).toBeInTheDocument();
    expect(within(history).getByText(': SOMETHING_NEW')).toBeInTheDocument();
    expect(within(history).getByText('Processing')).toBeInTheDocument();
    expect(within(history).getByText('€0.60 → 0.0000075 BTC')).toBeInTheDocument();
    expect(within(history).getByText('€0.60 → 0.0012 SPY')).toBeInTheDocument();
  });

  it('says which account the round-ups are charged to', async () => {
    const own: AccountView[] = [
      { id: 'a3', iban: 'LT249999963790690441', currency: 'USD', type: 'Individual', balance: 0, availableBalance: 0, status: 'Active' },
      { id: 'a1', iban: 'LT149999943148857045', currency: 'EUR', type: 'Individual', balance: 0, availableBalance: 0, status: 'Active' },
    ];
    open({ 'GET /api/accounts': { status: 200, body: own } });
    expect(await screen.findByText(/charged to the account of the card you paid with/)).toHaveTextContent(
      "If that account can't take it (not EUR, or blocked), it is charged to LT14 9999 9431 4885 7045.",
    );
  });

  it('says when there is no account to charge round-ups to', async () => {
    open({ 'GET /api/accounts': { status: 200, body: [] } });
    expect(await screen.findByText('Round-ups need an active EUR account.')).toBeInTheDocument();
  });

  it('downloads the tax statement of the chosen year with the name the API gives', async () => {
    const year = new Date().getFullYear() - 1;
    const calls = open({
      [`GET /api/investments/statement?year=${year}`]: {
        status: 200,
        body: 'executed_at_utc,type\r\n',
        headers: { 'Content-Type': 'text/csv', 'Content-Disposition': `attachment; filename=euroglobe-investments-${year}.csv; filename*=UTF-8''x` },
      },
    });
    // jsdom has no object URLs and doesn't download: record what the page asks for instead.
    const createObjectURL = vi.fn((_: Blob) => 'blob:statement');
    const revokeObjectURL = vi.fn();
    Object.assign(URL, { createObjectURL, revokeObjectURL });
    const saved: string[] = [];
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (this: HTMLAnchorElement) {
      saved.push(`${this.getAttribute('href')} ${this.download}`);
    });
    const user = userEvent.setup();
    const history = await screen.findByRole('region', { name: 'History' });
    await user.selectOptions(within(history).getByLabelText('Tax year'), String(year));
    await user.click(within(history).getByRole('button', { name: 'Export tax CSV statement' }));

    await vi.waitFor(() => expect(saved).toEqual([`blob:statement euroglobe-investments-${year}.csv`]));
    expect(await createObjectURL.mock.calls[0][0].text()).toBe('executed_at_utc,type\r\n');
    expect(revokeObjectURL).toHaveBeenCalledWith('blob:statement');
    expect(calls.find((c) => c.url.startsWith('/api/investments/statement'))?.headers.Authorization).toMatch(/^Bearer /);
    click.mockRestore();
    Reflect.deleteProperty(URL, 'createObjectURL');
    Reflect.deleteProperty(URL, 'revokeObjectURL');
  });

  it('shows why the statement could not be downloaded', async () => {
    const year = new Date().getFullYear();
    open({ [`GET /api/investments/statement?year=${year}`]: problem(503, 'UNAVAILABLE', 'Try again later') });
    const history = await screen.findByRole('region', { name: 'History' });
    await userEvent.setup().click(within(history).getByRole('button', { name: 'Export tax CSV statement' }));
    expect(await within(history).findByRole('alert')).toHaveTextContent('Try again later');
  });

  it('saves round-ups on, 2x, split 70/30', async () => {
    const calls = open({ 'PUT /api/investments/round-up-settings': ({ body }) => ({ status: 200, body: { ...roundUpSettings, ...(body as object) } }) });
    const form = await screen.findByRole('form', { name: 'Round-up settings' });
    const user = userEvent.setup();
    await user.click(within(form).getByLabelText(/Round up my card payments/));
    // A slider: set it straight to 2× (a pointer can't drag one in the test DOM).
    fireEvent.change(within(form).getByLabelText('Multiplier'), { target: { value: '2' } });
    expect(within(form).getByText(/invests €1.20/)).toBeInTheDocument();
    await user.clear(within(form).getByLabelText('Bitcoin percent'));
    await user.type(within(form).getByLabelText('Bitcoin percent'), '70');
    expect(within(form).getByText(/Total: 70%/)).toHaveTextContent('(must be 100%)');
    await user.type(within(form).getByLabelText('S&P 500 ETF percent'), '30');
    expect(within(form).getByText('Total: 100%')).toBeInTheDocument();
    await user.click(within(form).getByRole('button', { name: 'Save' }));

    expect(await within(form).findByRole('status')).toHaveTextContent('Saved.');
    expect(calls.find((c) => c.method === 'PUT')?.body).toEqual({
      enabled: true,
      multiplier: 2,
      allocations: [
        { asset: 'BTC', percent: 70 },
        { asset: 'SPY', percent: 30 },
      ],
    });
  });

  it('blocks saving round-ups on until the split adds up to 100', async () => {
    open();
    const form = await screen.findByRole('form', { name: 'Round-up settings' });
    const user = userEvent.setup();
    await user.click(within(form).getByLabelText(/Round up my card payments/));
    await user.clear(within(form).getByLabelText('Bitcoin percent'));
    expect(within(form).getByRole('button', { name: 'Save' })).toBeDisabled();
  });

  it('switches off with the saved split when the boxes do not add up', async () => {
    const saved = { ...roundUpSettings, enabled: true, allocations: [{ asset: 'BTC', percent: 70 }, { asset: 'SPY', percent: 30 }] };
    const calls = open({
      'GET /api/investments/round-up-settings': { status: 200, body: saved },
      'PUT /api/investments/round-up-settings': ({ body }) => ({ status: 200, body: { ...saved, ...(body as object) } }),
    });
    const form = await screen.findByRole('form', { name: 'Round-up settings' });
    const user = userEvent.setup();
    await user.clear(within(form).getByLabelText('S&P 500 ETF percent'));
    await user.click(within(form).getByLabelText(/Round up my card payments/));
    expect(within(form).getByText(/the saved split is kept/)).toBeInTheDocument();
    await user.click(within(form).getByRole('button', { name: 'Save' }));

    expect(await within(form).findByRole('status')).toHaveTextContent('Saved.');
    expect(calls.find((c) => c.method === 'PUT')?.body).toEqual({ enabled: false, multiplier: 1, allocations: saved.allocations });
    expect(within(form).getByLabelText('S&P 500 ETF percent')).toHaveValue('30');
  });

  it('adds up decimal percentages exactly', async () => {
    open();
    const form = await screen.findByRole('form', { name: 'Round-up settings' });
    const user = userEvent.setup();
    await user.clear(within(form).getByLabelText('Bitcoin percent'));
    await user.type(within(form).getByLabelText('Bitcoin percent'), '33,33');
    await user.type(within(form).getByLabelText('S&P 500 ETF percent'), '66.67');
    expect(within(form).getByText('Total: 100%')).toBeInTheDocument();
  });

  it('explains that verification is needed, and shows other errors', async () => {
    let attempt = 0;
    open({
      'PUT /api/investments/round-up-settings': () =>
        attempt++ === 0 ? problem(422, 'KYC_NOT_VERIFIED') : { status: 400, body: { title: 'Invalid', code: 'VALIDATION_FAILED', errors: { allocations: ['The percentages must add up to 100.'] } } },
    });
    const form = await screen.findByRole('form', { name: 'Round-up settings' });
    const user = userEvent.setup();
    await user.click(within(form).getByRole('button', { name: 'Save' }));
    expect(await within(form).findByRole('alert')).toHaveTextContent('Finish identity verification');
    await user.click(within(form).getByRole('button', { name: 'Save' }));
    expect(await within(form).findByRole('alert')).toHaveTextContent('The percentages must add up to 100.');
  });

  it('shows an empty history and a failed settings load', async () => {
    open({
      'GET /api/investments/round-ups?take=20': { status: 200, body: [] },
      'GET /api/investments/round-up-settings': { status: 500, body: { title: 'Server error' } },
    });
    expect(await screen.findByText(/No round-ups yet/)).toBeInTheDocument();
    const settings = screen.getByRole('region', { name: 'Settings' });
    expect(await within(settings).findByRole('alert')).toHaveTextContent('Server error');
  });

  it('shows a connection problem', async () => {
    fakeApi({});
    signedInAs(loginResult);
    renderApp('/investments/round-ups');
    const history = screen.getByRole('region', { name: 'History' });
    expect(await within(history).findByRole('alert')).toHaveTextContent('Cannot reach the server');
  });
});
