import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { MortgageDetails } from '../../api/mortgages';
import { fakeApi, problem } from '../../test/fakeApi';
import { loginResult, profile } from '../../test/fixtures';
import { active, approved, history, preview, quote, rejected, schedule, withVariableRate } from '../../test/mortgageFixtures';
import { renderApp, signedInAs } from '../../test/render';

afterEach(() => vi.unstubAllGlobals());

type Routes = Parameters<typeof fakeApi>[0];

/** Opens the mortgage page; `states` are what GET returns on each load (the last one repeats). */
function open(states: MortgageDetails[], overrides: Routes = {}) {
  let loads = 0;
  const calls = fakeApi({
    'GET /api/users/me': { status: 200, body: profile },
    'GET /api/mortgages/m-1': () => ({ status: 200, body: states[Math.min(loads++, states.length - 1)] }),
    'GET /api/mortgages/m-1/history': { status: 200, body: history },
    'GET /api/mortgages/m-1/schedule': { status: 200, body: schedule },
    'POST /api/mortgages/quote': { status: 200, body: quote },
    ...overrides,
  });
  signedInAs(loginResult);
  renderApp('/mortgages/m-1');
  return calls;
}

describe('SCR-07 to SCR-09: approved, choose the rate, sign', () => {
  it('shows the credit checks and both rate options', async () => {
    open([approved]);

    expect(await screen.findByRole('heading', { name: 'Approved' })).toBeInTheDocument();
    const checks = screen.getByRole('table', { name: 'Credit checks' });
    expect(within(checks).getByText('712')).toBeInTheDocument();
    expect(within(checks).getByText('at least 600')).toBeInTheDocument();
    expect(within(checks).getByText('27.6%')).toBeInTheDocument();
    expect(within(checks).getByText('for information')).toBeInTheDocument();
    const variable = await screen.findByRole('group', { name: 'Variable rate' });
    expect(within(variable).getByText('€1,072.31 a month')).toBeInTheDocument();
    expect(within(variable).getByText(/Euribor 2.75% \+ 1.40%/)).toBeInTheDocument();
    expect(screen.queryByRole('form', { name: 'Sign the contract' })).not.toBeInTheDocument();
    expect(screen.getByText('Application submitted', { exact: false })).toBeInTheDocument();
  });

  it('chooses a rate and then offers signing, which activates the mortgage', async () => {
    const calls = open([approved, withVariableRate, active], {
      'POST /api/mortgages/m-1/rate-decision': { status: 200, body: {} },
      'POST /api/mortgages/m-1/sign': { status: 200, body: active },
    });
    const user = userEvent.setup();
    await user.click(await screen.findByRole('button', { name: 'Choose variable' }));

    const sign = await screen.findByRole('form', { name: 'Sign the contract' });
    expect(within(sign).getByText(/A variable rate is set at today's Euribor/)).toBeInTheDocument();
    expect(within(screen.getByRole('group', { name: 'Variable rate' })).getByText('Chosen')).toBeInTheDocument();
    const submit = within(sign).getByRole('button', { name: 'Sign and receive the loan' });
    expect(submit).toBeDisabled();
    await user.type(within(sign).getByLabelText('Code from your authenticator app'), '12a3456');
    await user.click(submit);

    expect(await screen.findByRole('heading', { name: 'Your mortgage' })).toBeInTheDocument();
    expect(calls.find((c) => c.url.endsWith('/rate-decision'))?.body).toEqual({ rateType: 'Variable' });
    expect(calls.find((c) => c.url.endsWith('/sign'))?.body).toEqual({ totpCode: '123456' });
  });

  it('asks for a fresh code when the code is wrong', async () => {
    open([{ ...approved, rateType: 'Fixed', annualRate: 0.0365, monthlyPayment: 1017.41 }], { 'POST /api/mortgages/m-1/sign': problem(422, 'SCA_FAILED') });
    const user = userEvent.setup();
    const sign = await screen.findByRole('form', { name: 'Sign the contract' });
    expect(within(sign).queryByText(/today's Euribor/)).not.toBeInTheDocument();
    await user.type(within(sign).getByLabelText('Code from your authenticator app'), '000000');
    await user.click(within(sign).getByRole('button', { name: 'Sign and receive the loan' }));

    expect(await within(sign).findByRole('alert')).toHaveTextContent('That code is not valid.');
    expect(within(sign).getByLabelText('Code from your authenticator app')).toHaveValue('');
  });

  it('shows why choosing a rate failed', async () => {
    open([approved], { 'POST /api/mortgages/m-1/rate-decision': { status: 409, body: { title: 'Conflict', detail: 'Cannot choose a rate for a mortgage that is Active.' } } });
    await userEvent.setup().click(await screen.findByRole('button', { name: 'Choose fixed' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Cannot choose a rate');
  });
});

describe('SCR-07B: rejected', () => {
  it('gives the reasons and what to change', async () => {
    open([rejected]);

    expect(await screen.findByRole('heading', { name: "We can't offer this mortgage" })).toBeInTheDocument();
    expect(screen.getByText('Debt-to-income ratio 66.1% is above the 35.0% limit.')).toBeInTheDocument();
    expect(screen.getByText('Not passed')).toBeInTheDocument();
    expect(screen.getByText(/Borrow less, choose a longer term/)).toBeInTheDocument();
    expect(screen.queryByText(/larger down payment/)).not.toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Apply again with different details' })).toHaveAttribute('href', '/mortgages/apply');
  });

  it('suggests a larger down payment and checking the credit report when those failed', async () => {
    open([
      {
        ...rejected,
        scoring: {
          ...rejected.scoring!,
          rules: rejected.scoring!.rules.map((r) => (r.name === 'LTV' || r.name === 'CreditBureau' ? { ...r, passed: false } : { ...r, passed: true })),
        },
      },
    ]);

    expect(await screen.findByText(/larger down payment/)).toBeInTheDocument();
    expect(screen.getByText(/Check your credit report/)).toBeInTheDocument();
  });
});

describe('SCR-10: the active mortgage', () => {
  it('shows the balance, the payment and the first year of the schedule', async () => {
    open([active]);

    const summary = await screen.findByRole('region', { name: 'Your mortgage' });
    expect(within(summary).getByText('€200,000.00')).toBeInTheDocument();
    expect(within(summary).getByText('a month, next on 28 Dec 2026')).toBeInTheDocument();
    expect(within(summary).getByText('variable, follows Euribor')).toBeInTheDocument();
    expect(within(summary).getByText('25 years of payments left.')).toBeInTheDocument();
    const table = await screen.findByRole('table', { name: 'Installments' });
    expect(within(table).getAllByRole('row')).toHaveLength(13);
    await userEvent.setup().click(screen.getByRole('button', { name: 'Show all 300 payments' }));
    expect(within(table).getAllByRole('row')).toHaveLength(301);
    await userEvent.setup().click(screen.getByRole('button', { name: 'Show fewer' }));
    expect(within(table).getAllByRole('row')).toHaveLength(13);
  });

  it('previews both early repayment options and repays with the chosen one', async () => {
    const after = { ...active, remainingPrincipal: 190000, monthlyPayment: 1018.69 };
    const calls = open([active, after], {
      'GET /api/mortgages/m-1/amortize/preview?amount=10000': { status: 200, body: preview },
      'POST /api/mortgages/m-1/amortize': {
        status: 200,
        body: { ...preview, mode: 'ReducePayment', state: 'Active', closureReason: null, remainingPrincipal: 190000, monthlyPayment: 1018.69, remainingTermMonths: 300, nextDueDate: '2026-12-28', lastDueDate: '2051-11-28', interestSaved: 6083.49 },
      },
    });
    const user = userEvent.setup();
    const amountForm = await screen.findByRole('form', { name: 'Early repayment amount' });
    await user.type(within(amountForm).getByLabelText('Amount in EUR'), '10 000');
    await user.click(within(amountForm).getByRole('button', { name: 'Show options' }));

    const confirm = await screen.findByRole('form', { name: 'Confirm early repayment' });
    expect(within(confirm).getByText(/€1,071.87 a month for 22 years 11 months, last payment 28 Oct 2049/)).toBeInTheDocument();
    expect(within(confirm).getByText('You save €16,929.55 in interest')).toBeInTheDocument();
    expect(within(confirm).getByText('You save €6,083.49 in interest')).toBeInTheDocument();
    await user.click(within(confirm).getByLabelText(/Pay less each month/));
    await user.type(within(confirm).getByLabelText('Code from your authenticator app'), '123456');
    await user.click(within(confirm).getByRole('button', { name: 'Repay €10,000.00' }));

    expect(await screen.findByRole('status')).toHaveTextContent('New payment €1,018.69, 25 years left; you save €6,083.49 in interest.');
    expect(calls.find((c) => c.method === 'POST' && c.url.endsWith('/amortize'))?.body).toEqual({ amount: 10000, mode: 'ReducePayment', totpCode: '123456' });
    expect(calls.filter((c) => c.url === '/api/mortgages/m-1/schedule')).toHaveLength(2);
  });

  it('repays everything and says the mortgage is repaid', async () => {
    open([active, { ...active, state: 'Closed', closureReason: 'Repaid', remainingPrincipal: 0 }], {
      'GET /api/mortgages/m-1/amortize/preview?amount=200000': {
        status: 200,
        body: { ...preview, amount: 200000, fullRepayment: true, reduceTerm: { ...preview.reduceTerm, interestSaved: 121692.17 } },
      },
      'POST /api/mortgages/m-1/amortize': { status: 200, body: { amount: 200000, state: 'Closed', monthlyPayment: 0, remainingTermMonths: 0, interestSaved: 121692.17 } },
    });
    const user = userEvent.setup();
    await user.type(await screen.findByLabelText('Amount in EUR'), '200000');
    await user.click(screen.getByRole('button', { name: 'Show options' }));
    expect(await screen.findByText('This repays the whole mortgage and saves €121,692.17 in interest.')).toBeInTheDocument();
    await user.type(screen.getByLabelText('Code from your authenticator app'), '123456');
    await user.click(screen.getByRole('button', { name: 'Repay €200,000.00' }));

    expect(await screen.findByText('Fully repaid. Congratulations!')).toBeInTheDocument();
  });

  it('explains when only finishing sooner is possible', async () => {
    open([active], { 'GET /api/mortgages/m-1/amortize/preview?amount=199999.99': { status: 200, body: { ...preview, reducePayment: null } } });
    const user = userEvent.setup();
    await user.type(await screen.findByLabelText('Amount in EUR'), '199999,99');
    await user.click(screen.getByRole('button', { name: 'Show options' }));

    expect(await screen.findByText(/only finishing sooner is possible/)).toBeInTheDocument();
  });

  it('checks the amount before asking the API, and shows the API refusal', async () => {
    open([active], {
      'GET /api/mortgages/m-1/amortize/preview?amount=300000': {
        status: 422,
        body: { title: 'Refused', detail: 'At most the remaining principal, 200000.00 EUR, can be repaid.', code: 'AMOUNT_EXCEEDS_REMAINING' },
      },
    });
    const user = userEvent.setup();
    const input = await screen.findByLabelText('Amount in EUR');
    await user.click(screen.getByRole('button', { name: 'Show options' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Enter an amount greater than 0.');
    await user.type(input, '300000');
    await user.click(screen.getByRole('button', { name: 'Show options' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('At most the remaining principal');
  });

  it('asks for a fresh code when the repayment code is wrong', async () => {
    open([active], {
      'GET /api/mortgages/m-1/amortize/preview?amount=10000': { status: 200, body: preview },
      'POST /api/mortgages/m-1/amortize': problem(422, 'SCA_FAILED'),
    });
    const user = userEvent.setup();
    await user.type(await screen.findByLabelText('Amount in EUR'), '10000');
    await user.click(screen.getByRole('button', { name: 'Show options' }));
    await user.type(await screen.findByLabelText('Code from your authenticator app'), '111111');
    await user.click(screen.getByRole('button', { name: 'Repay €10,000.00' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('That code is not valid.');
  });

  it('shows other repayment refusals as the API words them', async () => {
    open([active], {
      'GET /api/mortgages/m-1/amortize/preview?amount=10000': { status: 200, body: preview },
      'POST /api/mortgages/m-1/amortize': { status: 422, body: { title: 'No', detail: 'The account does not have 10000.00 EUR available.', code: 'INSUFFICIENT_FUNDS' } },
    });
    const user = userEvent.setup();
    await user.type(await screen.findByLabelText('Amount in EUR'), '10000');
    await user.click(screen.getByRole('button', { name: 'Show options' }));
    await user.type(await screen.findByLabelText('Code from your authenticator app'), '111111');
    await user.click(screen.getByRole('button', { name: 'Repay €10,000.00' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('does not have 10000.00 EUR available');
  });
});

describe('SCR-10: overdue and closed', () => {
  const delinquent: MortgageDetails = { ...active, state: 'Delinquent', delinquentSince: '2026-12-28' };

  it('offers to pay what is overdue and goes back to normal', async () => {
    const calls = open([delinquent, active], { 'POST /api/mortgages/m-1/payments': { status: 200, body: { installmentsPaid: 1, amountPaid: 1072.31, state: 'Active' } } });

    const overdue = await screen.findByRole('region', { name: 'Payment overdue' });
    expect(within(overdue).getByText(/overdue since 28 Dec 2026/)).toBeInTheDocument();
    expect(screen.queryByRole('form', { name: 'Early repayment amount' })).not.toBeInTheDocument();
    await userEvent.setup().click(within(overdue).getByRole('button', { name: 'Pay overdue amount' }));

    expect(await screen.findByRole('form', { name: 'Early repayment amount' })).toBeInTheDocument();
    expect(calls.some((c) => c.method === 'POST' && c.url.endsWith('/payments'))).toBe(true);
  });

  it('explains when there is not enough money', async () => {
    open([{ ...delinquent, delinquentSince: null }], { 'POST /api/mortgages/m-1/payments': problem(422, 'INSUFFICIENT_FUNDS') });
    const overdue = await screen.findByRole('region', { name: 'Payment overdue' });
    expect(within(overdue).getByText(/overdue since its due date/)).toBeInTheDocument();
    await userEvent.setup().click(within(overdue).getByRole('button', { name: 'Pay overdue amount' }));

    expect(await within(overdue).findByRole('alert')).toHaveTextContent('does not have enough money');
  });

  it('shows other payment errors as the API words them', async () => {
    open([delinquent], { 'POST /api/mortgages/m-1/payments': { status: 409, body: { title: 'Conflict', detail: 'Changed meanwhile.' } } });
    const overdue = await screen.findByRole('region', { name: 'Payment overdue' });
    await userEvent.setup().click(within(overdue).getByRole('button', { name: 'Pay overdue amount' }));

    expect(await within(overdue).findByRole('alert')).toHaveTextContent('Changed meanwhile.');
  });

  it('says why a closed mortgage ended', async () => {
    open([{ ...active, state: 'Closed', closureReason: 'Terminated', rateType: 'Fixed' }], { 'GET /api/mortgages/m-1/schedule': { status: 200, body: [] } });

    expect(await screen.findByText(/terminated because payments stayed overdue/)).toBeInTheDocument();
    expect(screen.getByText('fixed for the whole term')).toBeInTheDocument();
    expect(await screen.findByText('No payments left.')).toBeInTheDocument();
  });

  it('shows the other states and load errors', async () => {
    open([{ ...approved, state: 'UnderReview', purpose: 'BuyToLet' }], { 'GET /api/mortgages/m-1/history': { status: 500, body: { title: 'History is down' } } });

    expect(await screen.findByText('Your application is being checked.')).toBeInTheDocument();
    expect(screen.getByText(/buy to let/)).toBeInTheDocument();
    expect(await screen.findByText('History is down')).toBeInTheDocument();
  });
});
