import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { LeasingContract } from '../../api/leasing';
import { fakeApi, problem } from '../../test/fakeApi';
import { loginResult, profile } from '../../test/fixtures';
import { active, approvedResult, checking, draft, leaseId, vehicles } from '../../test/leasingFixtures';
import { renderApp, signedInAs } from '../../test/render';

afterEach(() => vi.unstubAllGlobals());

type Routes = Parameters<typeof fakeApi>[0];

const insurerSaysNo: LeasingContract = {
  ...draft,
  status: 'Rejected',
  rejectionReason: 'Insurer declined: vehicle value above insurable limit',
  failedCheck: 'Insurance',
};

/** Opens the lease page; `states` are what GET returns on each load (the last one repeats). */
function open(states: LeasingContract[], overrides: Routes = {}) {
  let loads = 0;
  const calls = fakeApi({
    'GET /api/users/me': { status: 200, body: profile },
    'GET /api/leasing/vehicles': { status: 200, body: vehicles },
    'GET /api/accounts': { status: 200, body: [checking] },
    [`GET /api/leasing/${leaseId}`]: () => ({ status: 200, body: states[Math.min(loads++, states.length - 1)] }),
    ...overrides,
  });
  signedInAs(loginResult);
  renderApp(`/leasing/${leaseId}`);
  return calls;
}

async function accept(code = '123456') {
  const user = userEvent.setup();
  const form = await screen.findByRole('form', { name: 'Accept the agreement' });
  await user.type(within(form).getByLabelText('Code from your authenticator app'), code);
  await user.click(within(form).getByRole('button', { name: 'Accept agreement and authorize the first payment' }));
  return form;
}

function checkStatuses() {
  return within(screen.getByRole('table', { name: 'Approval checks' }))
    .getAllByRole('row')
    .map((row) => row.lastElementChild?.textContent);
}

describe('SCR-13 quote and acceptance', () => {
  it('shows the fee, what is due now and the checks still to run', async () => {
    open([draft]);

    expect(await screen.findByRole('heading', { name: /Audi Q4 45 e-tron lease/ })).toHaveTextContent('Quote');
    const quote = screen.getByRole('region', { name: 'Your quote' });
    expect(within(quote).getByText('€428.42')).toBeInTheDocument();
    expect(within(quote).getByText('20,000 km a year')).toBeInTheDocument();
    expect(within(quote).getByText('€6,048.42')).toBeInTheDocument();
    expect(within(quote).getByText(/LT12 1000 0111 0100 1000/)).toBeInTheDocument();
    expect(checkStatuses()).toEqual(['Checked when you accept', 'Checked when you accept', 'Checked when you accept']);
  });

  it('accepts only a six-digit code', async () => {
    open([draft]);
    const user = userEvent.setup();
    const form = await screen.findByRole('form', { name: 'Accept the agreement' });
    const button = within(form).getByRole('button', { name: 'Accept agreement and authorize the first payment' });
    expect(button).toBeDisabled();

    await user.type(within(form).getByLabelText('Code from your authenticator app'), '12a345');
    expect(button).toBeDisabled();
    await user.type(within(form).getByLabelText('Code from your authenticator app'), '6');
    expect(button).toBeEnabled();
  });

  it('activates the lease, shows all three checks passed and then the lease', async () => {
    const calls = open([draft, active], { [`POST /api/leasing/${leaseId}/approve`]: { status: 200, body: approvedResult } });

    await accept();

    expect(await screen.findByRole('heading', { name: 'All checks passed' })).toBeInTheDocument();
    expect(checkStatuses()).toEqual(['OK', 'OK', 'OK']);
    expect(screen.getByRole('region', { name: 'Active lease' })).toBeInTheDocument();
    expect(calls.find((c) => c.method === 'POST')?.body).toEqual({ totpCode: '123456' });
  });

  it('shows a refusal by the insurer: balance OK, insurer refused, dealer not checked, nothing charged', async () => {
    open([draft, insurerSaysNo], {
      [`POST /api/leasing/${leaseId}/approve`]: {
        status: 200,
        body: { ...approvedResult, status: 'Rejected', rejectionReason: insurerSaysNo.rejectionReason, failedCheck: 'Insurance' },
      },
    });

    await accept();

    const result = await screen.findByRole('region', { name: 'Not approved' });
    expect(within(result).getByText('Insurer declined: vehicle value above insurable limit')).toBeInTheDocument();
    expect(checkStatuses()).toEqual(['OK', 'Refused', 'Not checked']);
    expect(within(result).getByText(/Nothing was charged/)).toBeInTheDocument();
    expect(within(result).getByRole('link', { name: 'Choose a car again' })).toHaveAttribute('href', '/leasing/catalog');
  });

  it('turns a wrong code into a readable message and keeps the quote', async () => {
    open([draft], { [`POST /api/leasing/${leaseId}/approve`]: problem(403, 'INVALID_TOTP') });

    const form = await accept('000000');

    expect(await within(form).findByRole('alert')).toHaveTextContent('That code is not valid.');
    expect(within(form).getByLabelText('Code from your authenticator app')).toHaveValue('');
    expect(screen.getByRole('region', { name: 'Your quote' })).toBeInTheDocument();
  });

  it('explains a payment the account refused', async () => {
    open([draft], { [`POST /api/leasing/${leaseId}/approve`]: problem(422, 'INSUFFICIENT_FUNDS') });

    const form = await accept();

    expect(await within(form).findByRole('alert')).toHaveTextContent("There isn't enough money in the account");
  });

  it('reloads a quote that was decided elsewhere', async () => {
    open([draft, active], { [`POST /api/leasing/${leaseId}/approve`]: problem(409, 'INVALID_LEASING_STATE') });

    await accept();

    expect(await screen.findByRole('region', { name: 'Active lease' })).toBeInTheDocument();
  });
});

describe('a rejected lease opened later', () => {
  it.each([
    ['Balance', 'Insufficient balance for the down payment and first payment', ['Refused', 'Not checked', 'Not checked']],
    ['Dealer', 'Dealer: vehicle not available', ['OK', 'OK', 'Refused']],
  ] as const)('points at the %s check', async (failedCheck, rejectionReason, statuses) => {
    open([{ ...draft, status: 'Rejected', rejectionReason, failedCheck }]);

    expect(await screen.findByText(rejectionReason)).toBeInTheDocument();
    expect(checkStatuses()).toEqual(statuses);
  });

  it('shows only the reason when the API does not say which check', async () => {
    const older: LeasingContract = { ...insurerSaysNo };
    delete older.failedCheck;
    open([older]);

    expect(await screen.findByText('Insurer declined: vehicle value above insurable limit')).toBeInTheDocument();
    expect(screen.queryByRole('table', { name: 'Approval checks' })).not.toBeInTheDocument();
  });
});

describe('SCR-14 lease view', () => {
  it('shows the fee, next payment, account, cover and the yearly km limit', async () => {
    open([{ ...active, extendedWarranty: true, travelCoverage: true, insuranceMonthlyPrice: 83, monthlyFee: 451.42 }]);

    const lease = await screen.findByRole('region', { name: 'Active lease' });
    expect(within(lease).getByText('€451.42')).toBeInTheDocument();
    expect(within(lease).getByText('29 Dec 2026')).toBeInTheDocument();
    expect(within(lease).getByText('1 of 36')).toBeInTheDocument();
    expect(within(lease).getByText('LT12 1000 0111 0100 1000')).toBeInTheDocument();
    expect(within(lease).getByText(/Full Kasko \+ extended warranty \+ travel coverage/)).toBeInTheDocument();
    expect(within(lease).getByText('20,000 km a year')).toBeInTheDocument();
    expect(within(lease).getByText(/WAUZZZF40RA000001/)).toBeInTheDocument();
    expect(screen.queryByRole('table', { name: 'Approval checks' })).not.toBeInTheDocument();
    expect(screen.queryByText(/claim/i)).not.toBeInTheDocument();
  });

  it('shows a finished lease without a next payment', async () => {
    open([{ ...active, status: 'Closed', paymentsMade: 36, nextBillingDate: null }]);

    const lease = await screen.findByRole('region', { name: 'Lease finished' });
    expect(within(lease).getByText('None, all payments are made')).toBeInTheDocument();
    expect(within(lease).getByText('36 of 36')).toBeInTheDocument();
  });

  it('says when the lease is not found', async () => {
    open([draft], { [`GET /api/leasing/${leaseId}`]: problem(404, 'LEASING_NOT_FOUND', 'Leasing contract lsg-1 was not found.') });

    expect(await screen.findByRole('alert')).toHaveTextContent('Leasing contract lsg-1 was not found.');
  });
});
