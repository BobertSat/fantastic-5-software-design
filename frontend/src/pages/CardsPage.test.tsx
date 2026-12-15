import { act, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { AccountView, CardView } from '../api/types';
import { fakeApi, problem } from '../test/fakeApi';
import { assets, dashboard, loginResult, profile, roundUpSettings } from '../test/fixtures';
import { renderApp, signedInAs } from '../test/render';

afterEach(() => vi.unstubAllGlobals());

const physical: CardView = {
  id: 'c1',
  accountId: 'a1',
  type: 'Physical',
  status: 'Active',
  maskedNumber: '**** **** **** 5592',
  holderName: 'Ona Testaitė',
  expiryDate: '2029-12-31',
  dailyLimit: 1500,
  spentToday: 2.4,
  hasPin: true,
  createdAt: '2026-12-05T08:00:00Z',
};
const virtual: CardView = { ...physical, id: 'c2', type: 'Virtual', maskedNumber: '**** **** **** 4421', hasPin: false, spentToday: 0 };
const cancelled: CardView = { ...virtual, id: 'c3', status: 'Cancelled', maskedNumber: '**** **** **** 0001' };

const accounts: AccountView[] = [
  { id: 'a1', iban: 'LT121000011101001000', currency: 'EUR', type: 'Individual', balance: 100, availableBalance: 100, status: 'Active' },
  { id: 'a2', iban: 'LT601010012345678901', currency: 'EUR', type: 'Group', balance: 0, availableBalance: 0, status: 'Active' },
  { id: 'a3', iban: 'LT601010012345670000', currency: 'USD', type: 'Individual', balance: 0, availableBalance: 0, status: 'Blocked' },
];

function open(overrides: Parameters<typeof fakeApi>[0] = {}, cards: CardView[] = [physical, virtual, cancelled]) {
  const calls = fakeApi({
    'GET /api/users/me': { status: 200, body: profile },
    'GET /api/cards': { status: 200, body: cards },
    'GET /api/accounts': { status: 200, body: accounts },
    'GET /api/investments/round-up-settings': { status: 200, body: { ...roundUpSettings, enabled: true, allocations: [{ asset: 'BTC', percent: 80 }, { asset: 'SPY', percent: 20 }] } },
    'GET /api/investments/assets': { status: 200, body: assets },
    ...overrides,
  });
  signedInAs(loginResult);
  renderApp('/cards');
  return calls;
}

const panel = (name: string) => screen.findByRole('article', { name });

describe('cards (SCR-21)', () => {
  it('goes round the cards endlessly: after the last card comes the first, and before the first the last', async () => {
    open();
    const user = userEvent.setup();
    expect(await panel('Physical debit ..5592')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Next card' }));
    expect(await panel('Virtual debit ..4421')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Next card' }));
    expect(await panel('Physical debit ..5592')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Previous card' }));
    expect(await panel('Virtual debit ..4421')).toBeInTheDocument();
  });

  it('lists three cancelled cards and shows the rest on "Show N more"', async () => {
    const many = ['0001', '0002', '0003', '0004', '0005'].map((n, i) => ({ ...cancelled, id: `x${i}`, maskedNumber: `**** **** **** ${n}` }));
    open({}, [physical, ...many]);
    expect(await screen.findByText('Virtual debit ..0003')).toBeInTheDocument();
    expect(screen.queryByText('Virtual debit ..0004')).not.toBeInTheDocument();

    const user = userEvent.setup();
    await user.click(screen.getByRole('button', { name: 'Show 2 more' }));
    expect(screen.getByText('Virtual debit ..0005')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Show fewer' }));
    expect(screen.queryByText('Virtual debit ..0005')).not.toBeInTheDocument();
  });

  it('shows each card with its status and daily limit, the cancelled ones apart, and the round-up summary', async () => {
    open();
    const card = await panel('Physical debit ..5592');
    expect(within(card).getByText('ACTIVE')).toBeInTheDocument();
    expect(within(card).getByText(/Limit: €1,500.00\/day/)).toBeInTheDocument();
    expect(within(card).getByText(/spent today €2.40 · expires 12\/29 · PIN set/)).toBeInTheDocument();
    expect(within(card).getByRole('button', { name: 'Change Card PIN via SCA' })).toBeInTheDocument();

    // A virtual card has no PIN to change. It is the next card in the carousel.
    await userEvent.setup().click(screen.getByRole('button', { name: 'Next card' }));
    const second = await panel('Virtual debit ..4421');
    expect(within(second).queryByRole('button', { name: 'Change Card PIN via SCA' })).not.toBeInTheDocument();

    expect(screen.queryByRole('article', { name: 'Virtual debit ..0001' })).not.toBeInTheDocument();
    expect(screen.getByText('Virtual debit ..0001')).toBeInTheDocument();

    const roundUps = screen.getByRole('region', { name: 'Round-up micro-investments' });
    expect(await within(roundUps).findByText('ENABLED')).toBeInTheDocument();
    expect(within(roundUps).getByText('Asset: Bitcoin (BTC) 80%, S&P 500 ETF (SPY) 20%')).toBeInTheDocument();
    expect(within(roundUps).getByRole('link', { name: 'Change round-up settings' })).toHaveAttribute('href', '/investments/round-ups');
    expect(screen.getByRole('link', { name: 'Cards' })).toHaveClass('active');
  });

  it('freezes a card instantly and unfreezes it again', async () => {
    let status = 'Active';
    const calls = open({
      'GET /api/cards': () => ({ status: 200, body: [{ ...physical, status }] }),
      'POST /api/cards/c1/freeze': () => {
        status = 'Frozen';
        return { status: 200, body: { ...physical, status } };
      },
      'POST /api/cards/c1/unfreeze': () => {
        status = 'Active';
        return { status: 200, body: { ...physical, status } };
      },
    });
    const card = await panel('Physical debit ..5592');
    const user = userEvent.setup();
    await user.click(within(card).getByRole('button', { name: 'Freeze Card (Instant Lock)' }));
    expect(await within(card).findByText('FROZEN')).toBeInTheDocument();
    expect(within(card).getByRole('status')).toHaveTextContent('Card frozen.');

    await user.click(within(card).getByRole('button', { name: 'Unfreeze card' }));
    expect(await within(card).findByText('ACTIVE')).toBeInTheDocument();
    expect(calls.filter((c) => c.method === 'POST').map((c) => c.url)).toEqual(['/api/cards/c1/freeze', '/api/cards/c1/unfreeze']);
  });

  it('shows why a freeze was refused', async () => {
    open({ 'POST /api/cards/c1/freeze': { status: 409, body: { title: 'Conflict', code: 'INVALID_CARD_STATE', detail: 'Cannot freeze a card that is Cancelled.' } } });
    const card = await panel('Physical debit ..5592');
    await userEvent.setup().click(within(card).getByRole('button', { name: 'Freeze Card (Instant Lock)' }));
    expect(await within(card).findByRole('alert')).toHaveTextContent('Cannot freeze a card that is Cancelled.');
  });

  it('lowers the limit without a code', async () => {
    const calls = open({ 'PUT /api/cards/c1/limit': ({ body }) => ({ status: 200, body: { ...physical, ...(body as object) } }) });
    const card = await panel('Physical debit ..5592');
    const user = userEvent.setup();
    await user.click(within(card).getByRole('button', { name: 'Change limit' }));
    const form = within(card).getByRole('form', { name: 'Change limit' });
    await user.clear(within(form).getByLabelText(/New daily limit/));
    await user.type(within(form).getByLabelText(/New daily limit/), '500');
    expect(within(form).queryByLabelText('Code from your authenticator app')).not.toBeInTheDocument();
    await user.click(within(form).getByRole('button', { name: 'Save limit' }));

    expect(await within(card).findByRole('status')).toHaveTextContent('Daily limit is now €500.00.');
    expect(calls.find((c) => c.method === 'PUT')?.body).toEqual({ dailyLimit: 500 });
  });

  it('asks for the code to raise the limit, and checks the amount first', async () => {
    const calls = open({ 'PUT /api/cards/c1/limit': ({ body }) => ({ status: 200, body: { ...physical, ...(body as object) } }) });
    const card = await panel('Physical debit ..5592');
    const user = userEvent.setup();
    await user.click(within(card).getByRole('button', { name: 'Change limit' }));
    const form = within(card).getByRole('form', { name: 'Change limit' });
    const input = within(form).getByLabelText(/New daily limit/);
    const save = within(form).getByRole('button', { name: 'Save limit' });

    await user.clear(input);
    await user.type(input, 'abc');
    await user.click(save);
    expect(within(form).getByRole('alert')).toHaveTextContent('Enter the limit in euros');

    await user.clear(input);
    await user.type(input, '20000');
    await user.click(save);
    expect(within(form).getByRole('alert')).toHaveTextContent('at most €10,000.00');

    await user.clear(input);
    await user.type(input, '2000');
    await user.click(save);
    expect(within(form).getByRole('alert')).toHaveTextContent('Raising the limit needs the 6-digit code');
    expect(calls.some((c) => c.method === 'PUT')).toBe(false);

    await user.type(within(form).getByLabelText('Code from your authenticator app'), '123456');
    await user.click(save);
    expect(await within(card).findByRole('status')).toHaveTextContent('Daily limit is now €2,000.00.');
    expect(calls.find((c) => c.method === 'PUT')?.body).toEqual({ dailyLimit: 2000, totpCode: '123456' });
  });

  it('asks for the code when the limit was lowered elsewhere, so what looks like lowering is really raising', async () => {
    // The screen still says 1,500 but the server already has 500 (changed in another tab): 1,000 is a raise.
    let serverLimit = 1500;
    const calls = open({
      'GET /api/cards': () => ({ status: 200, body: [{ ...physical, dailyLimit: serverLimit }] }),
      'PUT /api/cards/c1/limit': ({ body }) => {
        const request = body as { dailyLimit: number; totpCode?: string };
        if (!request.totpCode) {
          return problem(422, 'SCA_FAILED', 'Confirm with a valid code from your authenticator app.');
        }
        serverLimit = request.dailyLimit;
        return { status: 200, body: { ...physical, dailyLimit: serverLimit } };
      },
    });
    const card = await panel('Physical debit ..5592');
    serverLimit = 500;
    const user = userEvent.setup();
    await user.click(within(card).getByRole('button', { name: 'Change limit' }));
    const form = within(card).getByRole('form', { name: 'Change limit' });
    await user.clear(within(form).getByLabelText(/New daily limit/));
    await user.type(within(form).getByLabelText(/New daily limit/), '1000');
    expect(within(form).queryByLabelText('Code from your authenticator app')).not.toBeInTheDocument();
    await user.click(within(form).getByRole('button', { name: 'Save limit' }));

    // Refused: the code field appears to retry, and the card shows the limit the server really has.
    expect(await within(card).findByText('Confirm with a valid code from your authenticator app.')).toBeInTheDocument();
    expect(await within(card).findByText(/Limit: €500.00\/day/)).toBeInTheDocument();
    await user.type(within(form).getByLabelText('Code from your authenticator app'), '123456');
    await user.click(within(form).getByRole('button', { name: 'Save limit' }));
    expect(await within(card).findByRole('status')).toHaveTextContent('Daily limit is now €1,000.00.');
    expect(calls.filter((c) => c.method === 'PUT').map((c) => c.body)).toEqual([{ dailyLimit: 1000 }, { dailyLimit: 1000, totpCode: '123456' }]);
  });

  it('changes the PIN with a 2FA code, refusing weak PINs before calling the API', async () => {
    let attempt = 0;
    const calls = open({
      'POST /api/cards/c1/pin': () => (attempt++ === 0 ? problem(422, 'SCA_FAILED', 'Confirm with a valid code from your authenticator app.') : { status: 204 }),
    });
    const card = await panel('Physical debit ..5592');
    const user = userEvent.setup();
    await user.click(within(card).getByRole('button', { name: 'Change Card PIN via SCA' }));
    const form = within(card).getByRole('form', { name: 'Change PIN' });
    const pin = within(form).getByLabelText('New PIN (4 digits)');
    const code = within(form).getByLabelText('Code from your authenticator app');
    const submit = within(form).getByRole('button', { name: 'Change PIN' });

    await user.type(pin, '123');
    await user.click(submit);
    expect(within(form).getByRole('alert')).toHaveTextContent('exactly 4 digits');
    await user.type(pin, '4');
    await user.click(submit);
    expect(within(form).getByRole('alert')).toHaveTextContent('straight run like 1234');
    await user.clear(pin);
    await user.type(pin, '2580');
    await user.click(submit);
    expect(within(form).getByRole('alert')).toHaveTextContent('6-digit code');
    expect(calls.some((c) => c.url === '/api/cards/c1/pin')).toBe(false);

    await user.type(code, '111111');
    await user.click(submit);
    expect(await within(card).findByText('Confirm with a valid code from your authenticator app.')).toBeInTheDocument();
    expect(code).toHaveValue('');

    await user.type(code, '222222');
    await user.click(submit);
    expect(await within(card).findByRole('status')).toHaveTextContent('PIN changed.');
    expect(calls.filter((c) => c.url === '/api/cards/c1/pin').map((c) => c.body)).toEqual([
      { newPin: '2580', totpCode: '111111' },
      { newPin: '2580', totpCode: '222222' },
    ]);
  });

  it('cancels a card only after the confirmation', async () => {
    const calls = open({ 'POST /api/cards/c2/cancel': { status: 200, body: { ...virtual, status: 'Cancelled' } } });
    const user = userEvent.setup();
    await user.click(await screen.findByRole('button', { name: 'Next card' }));
    const card = await panel('Virtual debit ..4421');
    await user.click(within(card).getByRole('button', { name: 'Cancel card' }));
    expect(within(card).getByText(/Cancelling is permanent/)).toBeInTheDocument();
    await user.click(within(card).getByRole('button', { name: 'Keep it' }));
    expect(within(card).queryByText(/Cancelling is permanent/)).not.toBeInTheDocument();

    await user.click(within(card).getByRole('button', { name: 'Cancel card' }));
    await user.click(within(card).getByRole('button', { name: 'Yes, cancel this card' }));
    expect(calls.some((c) => c.method === 'POST' && c.url === '/api/cards/c2/cancel')).toBe(true);
  });

  it('issues a virtual card on an own active account and shows the full number once', async () => {
    const calls = open({
      'POST /api/cards': ({ body }) => ({ status: 201, body: { card: { ...virtual, id: 'c9', maskedNumber: '**** **** **** 7788', dailyLimit: (body as { dailyLimit: number }).dailyLimit }, cardNumber: '4896371234567788' } }),
    });
    const form = await screen.findByRole('form', { name: 'Issue a card' });
    // The vault (group) account and the blocked one can't have a card.
    expect(within(form).getAllByRole('option')).toHaveLength(1);
    const user = userEvent.setup();
    expect(within(form).queryByLabelText('PIN (4 digits)')).not.toBeInTheDocument();
    await user.clear(within(form).getByLabelText(/Daily limit in EUR/));
    await user.type(within(form).getByLabelText(/Daily limit in EUR/), '500');
    await user.click(within(form).getByRole('button', { name: 'Issue card' }));

    // The new card opens in a window over the page; Done is ready to press.
    const issued = await screen.findByRole('dialog', { name: 'Your new virtual card is ready' });
    expect(within(issued).getByText('4896 3712 3456 7788')).toBeInTheDocument();
    expect(within(issued).getByRole('button', { name: 'Done' })).toHaveFocus();
    expect(calls.find((c) => c.method === 'POST' && c.url === '/api/cards')?.body).toEqual({ accountId: 'a1', type: 'Virtual', dailyLimit: 500 });

    await user.click(within(issued).getByRole('button', { name: 'Done' }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(screen.queryByText('4896 3712 3456 7788')).not.toBeInTheDocument();
  });

  it("keeps the new card window open on the browser's Back, with a reminder to save the number", async () => {
    open({ 'POST /api/cards': { status: 201, body: { card: virtual, cardNumber: '4896371234564421' } } });
    const form = await screen.findByRole('form', { name: 'Issue a card' });
    const user = userEvent.setup();
    await user.click(within(form).getByRole('button', { name: 'Issue card' }));
    const dialog = await screen.findByRole('dialog');

    act(() => window.dispatchEvent(new PopStateEvent('popstate')));
    expect(within(dialog).getByRole('alert')).toHaveTextContent("Save the card number first, then press Done. It won't be shown again.");
    expect(within(dialog).getByText('4896 3712 3456 4421')).toBeInTheDocument();

    await user.click(within(dialog).getByRole('button', { name: 'Done' }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });

  it('closes the new card window with Esc too', async () => {
    open({ 'POST /api/cards': { status: 201, body: { card: virtual, cardNumber: '4896371234564421' } } });
    const form = await screen.findByRole('form', { name: 'Issue a card' });
    const user = userEvent.setup();
    await user.click(within(form).getByRole('button', { name: 'Issue card' }));
    expect(await screen.findByRole('dialog')).toBeInTheDocument();
    await user.keyboard('{Escape}');
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });

  it('needs a valid PIN for a physical card', async () => {
    const calls = open({ 'POST /api/cards': { status: 201, body: { card: physical, cardNumber: '4896371234565592' } } });
    const form = await screen.findByRole('form', { name: 'Issue a card' });
    const user = userEvent.setup();
    await user.click(within(form).getByLabelText('Physical'));
    await user.click(within(form).getByRole('button', { name: 'Issue card' }));
    expect(within(form).getByRole('alert')).toHaveTextContent('exactly 4 digits');
    await user.type(within(form).getByLabelText('PIN (4 digits)'), '1111');
    await user.click(within(form).getByRole('button', { name: 'Issue card' }));
    expect(within(form).getByRole('alert')).toHaveTextContent('not all the same digit');
    expect(calls.some((c) => c.method === 'POST')).toBe(false);

    await user.clear(within(form).getByLabelText('PIN (4 digits)'));
    await user.type(within(form).getByLabelText('PIN (4 digits)'), '2580');
    await user.click(within(form).getByRole('button', { name: 'Issue card' }));
    expect(await screen.findByText('4896 3712 3456 5592')).toBeInTheDocument();
    expect(calls.find((c) => c.method === 'POST')?.body).toEqual({ accountId: 'a1', type: 'Physical', dailyLimit: 1500, pin: '2580' });
  });

  it("shows the API's reason when issuing fails", async () => {
    open({ 'POST /api/cards': problem(422, 'KYC_NOT_VERIFIED', 'Finish verification first.') });
    const form = await screen.findByRole('form', { name: 'Issue a card' });
    await userEvent.setup().click(within(form).getByRole('button', { name: 'Issue card' }));
    expect(await within(form).findByRole('alert')).toHaveTextContent('Finish verification first.');
  });

  it('explains when there are no cards or no account to issue one on', async () => {
    open({ 'GET /api/accounts': { status: 200, body: [accounts[1]] } }, []);
    expect(await screen.findByText('You have no cards yet. Issue one below.')).toBeInTheDocument();
    expect(await screen.findByText('You need an active account before a card can be issued.')).toBeInTheDocument();
  });

  it('shows a connection problem', async () => {
    fakeApi({});
    signedInAs(loginResult);
    renderApp('/cards');
    const cards = screen.getByRole('region', { name: 'My cards' });
    expect(await within(cards).findByRole('alert')).toHaveTextContent('Cannot reach the server');
  });
});

describe('active cards on the dashboard (SCR-05)', () => {
  function openDashboard(cards: Parameters<typeof fakeApi>[0][string]) {
    const calls = fakeApi({
      'GET /api/users/me': { status: 200, body: profile },
      'GET /api/dashboard': { status: 200, body: dashboard },
      'GET /api/cards': cards,
    });
    signedInAs(loginResult);
    renderApp('/');
    return calls;
  }

  it('lists the cards that are not cancelled and freezes one instantly, like the [ Freeze Card ] button', async () => {
    let status = 'Active';
    const calls = fakeApi({
      'GET /api/users/me': { status: 200, body: profile },
      'GET /api/dashboard': { status: 200, body: dashboard },
      'GET /api/cards': () => ({ status: 200, body: [{ ...physical, status }, cancelled] }),
      'POST /api/cards/c1/freeze': () => {
        status = 'Frozen';
        return { status: 200, body: { ...physical, status } };
      },
    });
    signedInAs(loginResult);
    renderApp('/');
    const section = await screen.findByRole('region', { name: 'Active cards' });
    expect(await within(section).findByText(/Physical debit ..5592 –/)).toHaveTextContent('Physical debit ..5592 – ACTIVE | Daily limit: €1,500.00');
    expect(within(section).queryByText(/..0001/)).not.toBeInTheDocument();
    expect(within(section).getByRole('link', { name: 'Manage cards' })).toHaveAttribute('href', '/cards');

    await userEvent.setup().click(within(section).getByRole('button', { name: 'Freeze Physical debit ..5592' }));
    expect(await within(section).findByText('FROZEN')).toBeInTheDocument();
    expect(within(section).getByRole('button', { name: 'Unfreeze Physical debit ..5592' })).toBeInTheDocument();
    expect(calls.filter((c) => c.method === 'POST').map((c) => c.url)).toEqual(['/api/cards/c1/freeze']);
  });

  it('shows why a freeze from the dashboard failed', async () => {
    fakeApi({
      'GET /api/users/me': { status: 200, body: profile },
      'GET /api/dashboard': { status: 200, body: dashboard },
      'GET /api/cards': { status: 200, body: [physical] },
      'POST /api/cards/c1/freeze': problem(409, 'INVALID_CARD_STATE', 'Cannot freeze a card that is Cancelled.'),
    });
    signedInAs(loginResult);
    renderApp('/');
    const section = await screen.findByRole('region', { name: 'Active cards' });
    await userEvent.setup().click(await within(section).findByRole('button', { name: 'Freeze Physical debit ..5592' }));
    expect(await within(section).findByRole('alert')).toHaveTextContent('Cannot freeze a card that is Cancelled.');
  });

  it('points to issuing a card when there is none', async () => {
    openDashboard({ status: 200, body: [cancelled] });
    const section = await screen.findByRole('region', { name: 'Active cards' });
    expect(await within(section).findByRole('link', { name: 'Issue a card' })).toHaveAttribute('href', '/cards');
  });

  it('stays quiet when the cards cannot be loaded, without an error over the overview', async () => {
    openDashboard({ status: 500, body: { title: 'Server error' } });
    const section = await screen.findByRole('region', { name: 'Active cards' });
    expect(await within(section).findByText("Your cards couldn't be loaded right now.")).toBeInTheDocument();
    expect(within(section).queryByRole('alert')).not.toBeInTheDocument();
  });
});
