import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { Withdrawal } from '../../api/vaults';
import { fakeApi, problem } from '../../test/fakeApi';
import { loginResult, profile } from '../../test/fixtures';
import { renderApp, signedInAs } from '../../test/render';
import { active, me, pending, tomas, vaultId, withdrawalId } from '../../test/vaultFixtures';

beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'] });
  vi.setSystemTime(new Date('2026-12-10T12:30:00Z'));
});

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

type Routes = Parameters<typeof fakeApi>[0];

const decided = '2026-12-10T12:31:00Z';
const url = `/api/vaults/${vaultId}/withdrawals/${withdrawalId}`;

const executed: Withdrawal = {
  ...pending,
  status: 'Executed',
  approvals: 2,
  decidedAt: decided,
  votes: [...pending.votes, { userId: me, decision: 'Approve', at: decided }],
};

/** Opens the request page; `states` are what GET returns on each load (the last one repeats). */
function open(states: Withdrawal[], overrides: Routes = {}) {
  let loads = 0;
  const calls = fakeApi({
    'GET /api/users/me': { status: 200, body: profile },
    [`GET ${url}`]: () => ({ status: 200, body: states[Math.min(loads++, states.length - 1)] }),
    ...overrides,
  });
  signedInAs(loginResult);
  renderApp(`/vaults/${vaultId}/withdrawals/${withdrawalId}`);
  return calls;
}

async function decide(button: string, code = '123456') {
  const user = userEvent.setup();
  const form = await screen.findByRole('form', { name: 'Your decision' });
  await user.type(within(form).getByLabelText('Code from your authenticator app'), code);
  await user.click(within(form).getByRole('button', { name: button }));
  return form;
}

function stepStatuses() {
  return within(screen.getByRole('table', { name: 'Payout steps' }))
    .getAllByRole('row')
    .map((row) => row.lastElementChild?.textContent);
}

describe('SCR-19 a pending request', () => {
  it('shows who asked, for what, the votes and the time left', async () => {
    open([pending]);

    expect(await screen.findByRole('heading', { name: /Withdrawal of €900.00/ })).toHaveTextContent('Waiting for approvals');
    const request = screen.getByRole('region', { name: 'Request' });
    // Once as the requester, once in the votes: the request is their approval.
    expect(within(request).getAllByText('Member 22222222')).toHaveLength(2);
    expect(within(request).getByText('LT12 1000 0111 0100 1000')).toBeInTheDocument();
    expect(within(request).getByText('Hotel in Riga')).toBeInTheDocument();
    expect(within(request).getByText('1 of 2')).toBeInTheDocument();
    expect(within(request).getByText(/20 h 30 min left/)).toBeInTheDocument();
    expect(within(screen.getByRole('list', { name: 'Votes' })).getByText(/approved/)).toBeInTheDocument();
  });

  it('offers approve and reject, each needing a six-digit code', async () => {
    open([pending]);
    const user = userEvent.setup();

    const form = await screen.findByRole('form', { name: 'Your decision' });
    expect(within(form).getByRole('button', { name: 'Approve and sign' })).toBeDisabled();
    expect(within(form).getByRole('button', { name: 'Reject' })).toBeDisabled();
    await user.type(within(form).getByLabelText('Code from your authenticator app'), '123456');
    expect(within(form).getByRole('button', { name: 'Approve and sign' })).toBeEnabled();
    expect(within(form).queryByRole('button', { name: 'Cancel request' })).not.toBeInTheDocument();
  });

  it('the approval that reaches the threshold pays out, and SCR-20 shows all three steps passed', async () => {
    const calls = open([pending, executed], {
      [`POST ${url}/approve`]: { status: 200, body: { status: 'Executed', approvals: 2, required: 2, failureReason: null, failedStep: null } },
    });

    await decide('Approve and sign');

    const result = await screen.findByRole('region', { name: 'Result' });
    expect(stepStatuses()).toEqual(['OK', 'OK', 'OK']);
    expect(within(result).getByText('€900.00 was paid to LT12 1000 0111 0100 1000.')).toBeInTheDocument();
    expect(screen.getByRole('heading', { name: /Withdrawal of €900.00/ })).toHaveTextContent('Paid out');
    expect(calls.find((c) => c.method === 'POST')?.body).toEqual({ decision: 'Approve', totpCode: '123456' });
  });

  it('a rejection ends the request and releases the money', async () => {
    const rejected: Withdrawal = { ...pending, status: 'Rejected', decidedAt: decided, votes: [...pending.votes, { userId: me, decision: 'Reject', at: decided }] };
    const calls = open([pending, rejected], {
      [`POST ${url}/approve`]: { status: 200, body: { status: 'Rejected', approvals: 1, required: 2, failureReason: null, failedStep: null } },
    });

    await decide('Reject');

    const result = await screen.findByRole('region', { name: 'Result' });
    expect(within(result).getByText(/Rejected by/)).toHaveTextContent('Rejected by You.');
    expect(within(result).getByText('Nothing was paid, and the reserved money was released.')).toBeInTheDocument();
    expect(screen.queryByRole('table', { name: 'Payout steps' })).not.toBeInTheDocument();
    expect(calls.find((c) => c.method === 'POST')?.body).toEqual({ decision: 'Reject', totpCode: '123456' });
  });

  it('the requester can only cancel, which is a rejection', async () => {
    const mine: Withdrawal = { ...pending, requestedBy: me, votes: [{ userId: me, decision: 'Approve', at: pending.createdAt }] };
    const cancelled: Withdrawal = { ...mine, status: 'Rejected', decidedAt: decided, votes: [{ userId: me, decision: 'Reject', at: decided }] };
    const calls = open([mine, cancelled], {
      [`POST ${url}/approve`]: { status: 200, body: { status: 'Rejected', approvals: 0, required: 2, failureReason: null, failedStep: null } },
    });

    const form = await decide('Cancel request');
    expect(within(form).queryByRole('button', { name: 'Approve and sign' })).not.toBeInTheDocument();

    expect(await screen.findByText('Cancelled by the member who requested it (you).')).toBeInTheDocument();
    expect(calls.find((c) => c.method === 'POST')?.body).toEqual({ decision: 'Reject', totpCode: '123456' });
  });

  it('someone who has voted sees no buttons, only what the request waits for', async () => {
    open([{ ...pending, required: 3, approvals: 2, votes: [...pending.votes, { userId: me, decision: 'Approve', at: decided }] }]);

    const decision = await screen.findByRole('region', { name: 'Your decision' });
    expect(decision).toHaveTextContent('You approved this request. It waits for 1 more approval.');
    expect(screen.queryByRole('button', { name: 'Approve and sign' })).not.toBeInTheDocument();
  });

  it('turns the buttons off when the time is up', async () => {
    vi.setSystemTime(new Date('2026-12-11T09:00:01Z'));
    open([pending]);

    const form = await screen.findByRole('form', { name: 'Your decision' });
    expect(within(form).getByText(/The time to approve is over/)).toBeInTheDocument();
    expect(within(form).getByLabelText('Code from your authenticator app')).toBeDisabled();
    expect(within(form).getByRole('button', { name: 'Approve and sign' })).toBeDisabled();
    expect(within(screen.getByRole('region', { name: 'Request' })).getByText(/Expired/)).toBeInTheDocument();
  });

  it('explains a request that expired on the server and shows it closed', async () => {
    open([pending, { ...pending, status: 'Expired', decidedAt: decided }], { [`POST ${url}/approve`]: problem(409, 'WITHDRAWAL_EXPIRED') });

    await decide('Approve and sign');

    expect(await screen.findByText(/Not enough members approved within 24 hours/)).toBeInTheDocument();
  });

  it('turns a wrong code into a readable message and clears it', async () => {
    open([pending], { [`POST ${url}/approve`]: problem(403, 'INVALID_TOTP') });

    const form = await decide('Approve and sign', '000000');

    expect(await within(form).findByRole('alert')).toHaveTextContent('That code is not valid.');
    expect(within(form).getByLabelText('Code from your authenticator app')).toHaveValue('');
  });
});

describe('SCR-20 a decided request opened later', () => {
  it('points at the step that stopped the payout', async () => {
    open([
      {
        ...executed,
        status: 'Rejected',
        failureReason: 'ExecutePaymentHandler: The payment was refused.',
        failedStep: 'Payment',
      },
    ]);

    const result = await screen.findByRole('region', { name: 'Result' });
    expect(stepStatuses()).toEqual(['OK', 'OK', 'Failed']);
    expect(within(result).getByText('ExecutePaymentHandler: The payment was refused.')).toBeInTheDocument();
    expect(within(result).getByText(/reserved money was released/)).toBeInTheDocument();
  });

  it('shows only the reason when the API does not say which step', async () => {
    const older: Withdrawal = { ...executed, status: 'Rejected', failureReason: 'BalanceValidator: Not enough money.' };
    delete older.failedStep;
    open([older]);

    expect(await screen.findByText('BalanceValidator: Not enough money.')).toBeInTheDocument();
    expect(screen.queryByRole('table', { name: 'Payout steps' })).not.toBeInTheDocument();
  });

  it("names the member who rejected someone else's request", async () => {
    open([{ ...pending, status: 'Rejected', decidedAt: decided, votes: [...pending.votes, { userId: tomas, decision: 'Reject', at: decided }] }]);

    expect(await screen.findByText(/Rejected by/)).toHaveTextContent('Rejected by Member 33333333.');
  });

  it('says an expired request released the money', async () => {
    open([{ ...pending, status: 'Expired', decidedAt: pending.expiresAt }]);

    const result = await screen.findByRole('region', { name: 'Result' });
    expect(result).toHaveTextContent('Not enough members approved within 24 hours. Nothing was paid, and the reserved money was released.');
    expect(screen.getByRole('heading', { name: /Withdrawal/ })).toHaveTextContent('Expired');
  });

  it('says when the request is not found', async () => {
    open([pending], { [`GET ${url}`]: problem(404, 'WITHDRAWAL_NOT_FOUND', 'Withdrawal wdr-1 was not found.') });

    expect(await screen.findByRole('alert')).toHaveTextContent('Withdrawal wdr-1 was not found.');
  });
});

describe('from the vault ledger', () => {
  it("opens a request the user hasn't voted on as Decide", async () => {
    fakeApi({
      'GET /api/users/me': { status: 200, body: profile },
      [`GET /api/vaults/${vaultId}`]: { status: 200, body: active },
      [`GET /api/vaults/${vaultId}/withdrawals`]: { status: 200, body: [pending, { ...executed, id: 'wdr-0', reason: 'Ferry tickets' }] },
      [`GET ${url}`]: { status: 200, body: pending },
    });
    signedInAs(loginResult);
    renderApp(`/vaults/${vaultId}`);
    const user = userEvent.setup();

    const requests = await screen.findByRole('table', { name: 'Withdrawal requests' });
    const links = within(requests).getAllByRole('link');
    expect(links.map((l) => l.textContent)).toEqual(['Decide', 'Open']);
    await user.click(within(requests).getByRole('link', { name: 'Open the €900.00 request: Hotel in Riga' }));

    expect(await screen.findByRole('form', { name: 'Your decision' })).toBeInTheDocument();
  });
});

describe('a failed profile load', () => {
  // The page needs the profile to know who "you" are; without it, show the error instead of loading forever.
  it('shows the error', async () => {
    open([pending], { 'GET /api/users/me': { status: 500, body: { title: 'Profile unavailable' } } });
    expect(await screen.findByText('Profile unavailable')).toBeInTheDocument();
    expect(screen.queryByText(/Loading/)).not.toBeInTheDocument();
  });
});
