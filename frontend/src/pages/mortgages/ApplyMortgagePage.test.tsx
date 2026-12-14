import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { fakeApi, problem } from '../../test/fakeApi';
import { loginResult, profile } from '../../test/fixtures';
import { approved, eurAccount, history, quote } from '../../test/mortgageFixtures';
import { renderApp, signedInAs } from '../../test/render';

afterEach(() => vi.unstubAllGlobals());

const routes = {
  'GET /api/users/me': { status: 200, body: profile },
  'GET /api/accounts': { status: 200, body: [eurAccount, { ...eurAccount, id: 'acc-usd', currency: 'USD' }] },
  'POST /api/mortgages/quote': { status: 200, body: quote },
};

function open(overrides: Parameters<typeof fakeApi>[0] = {}) {
  const calls = fakeApi({ ...routes, ...overrides });
  signedInAs(loginResult);
  renderApp('/mortgages/apply');
  return calls;
}

async function fillIn(user: ReturnType<typeof userEvent.setup>, { income = '4800' } = {}) {
  const form = await screen.findByRole('form', { name: 'Mortgage application' });
  await user.type(within(form).getByLabelText('Property price (EUR)'), '250000');
  await user.type(within(form).getByLabelText('Down payment (EUR)'), '50000');
  await user.type(within(form).getByLabelText('Net monthly income (EUR)'), income);
  await user.clear(within(form).getByLabelText('Other loan payments per month (EUR)'));
  await user.type(within(form).getByLabelText('Other loan payments per month (EUR)'), '250');
  await user.type(within(form).getByLabelText('Proof of income (document reference)'), 'uploads/bank_statement.pdf');
  return form;
}

describe('SCR-06 mortgage application', () => {
  it('estimates both installments, the LTV and the DTI while typing', async () => {
    const calls = open();
    const user = userEvent.setup();
    const form = await fillIn(user);

    const estimate = await within(form).findByRole('region', { name: 'Estimate' });
    expect(await within(estimate).findByText('€1,017.41')).toBeInTheDocument();
    expect(within(estimate).getByText('€1,072.31')).toBeInTheDocument();
    expect(within(estimate).getByText('80.0%')).toHaveClass('gain');
    expect(within(estimate).getByText('27.5%')).toHaveClass('gain'); // (250 + 1,072.31) / 4,800, the higher installment
    expect(within(form).getByText('€200,000.00')).toBeInTheDocument();
    expect(calls.filter((c) => c.method === 'POST' && c.url === '/api/mortgages/quote').at(-1)?.body).toEqual({ amount: 200000, termMonths: 300 });
  });

  it('marks a DTI above the limit before applying', async () => {
    open();
    const form = await fillIn(userEvent.setup(), { income: '2000' });

    expect(await within(form).findByText('66.1%')).toHaveClass('loss');
  });

  it('asks for the price first and shows quote errors', async () => {
    open({ 'POST /api/mortgages/quote': { status: 400, body: { title: 'Bad', code: 'VALIDATION_FAILED', errors: { amount: ['Must be between 10000 and 2000000.'] } } } });
    const form = await screen.findByRole('form', { name: 'Mortgage application' });
    expect(within(form).getByText('Enter the price and the down payment to see your monthly payment.')).toBeInTheDocument();
    const user = userEvent.setup();
    await user.type(within(form).getByLabelText('Property price (EUR)'), '5000');
    await user.type(within(form).getByLabelText('Down payment (EUR)'), '1000');

    expect(await within(form).findByText('Must be between 10000 and 2000000.')).toBeInTheDocument();
  });

  it('applies with only EUR accounts offered and opens the decision', async () => {
    const calls = open({
      'POST /api/mortgages': { status: 201, body: approved },
      'GET /api/mortgages/m-1': { status: 200, body: approved },
      'GET /api/mortgages/m-1/history': { status: 200, body: history },
    });
    const user = userEvent.setup();
    const form = await fillIn(user);
    expect(within(form).getAllByRole('option', { name: /LT12/ })).toHaveLength(1);
    await user.click(within(form).getByLabelText('Buy to let'));
    await user.click(within(form).getByRole('checkbox'));
    await user.click(within(form).getByRole('button', { name: 'Apply' }));

    expect(await screen.findByRole('heading', { name: 'Approved' })).toBeInTheDocument();
    expect(calls.find((c) => c.method === 'POST' && c.url === '/api/mortgages')?.body).toEqual({
      propertyValue: 250000,
      downPayment: 50000,
      amount: 200000,
      termMonths: 300,
      purpose: 'BuyToLet',
      netMonthlyIncome: 4800,
      existingMonthlyDebt: 250,
      accountId: 'acc-eur',
      incomeProofDocumentRef: 'uploads/bank_statement.pdf',
      creditCheckConsent: true,
    });
  });

  it('shows the API field errors next to the fields', async () => {
    open({
      'POST /api/mortgages': {
        status: 400,
        body: {
          title: 'Invalid',
          code: 'VALIDATION_FAILED',
          errors: { creditCheckConsent: ['Consent to the automated credit check is required.'], termMonths: ['Too short.'], amount: ['Too small.'] },
        },
      },
    });
    const user = userEvent.setup();
    const form = await fillIn(user);
    await user.selectOptions(within(form).getByLabelText('Term'), '10');
    await user.click(within(form).getByRole('button', { name: 'Apply' }));

    expect(await within(form).findByRole('alert')).toHaveTextContent('Please correct the marked fields.');
    expect(within(form).getByText('Consent to the automated credit check is required.')).toBeInTheDocument();
    expect(within(form).getByText('Too short.')).toBeInTheDocument();
    expect(within(form).getByText('Too small.')).toBeInTheDocument();
  });

  it('marks amounts it cannot read without calling the API (e.g. browser autofill)', async () => {
    const calls = open();
    const form = await screen.findByRole('form', { name: 'Mortgage application' });
    const user = userEvent.setup();
    await user.type(within(form).getByLabelText('Property price (EUR)'), 'abc');
    await user.type(within(form).getByLabelText('Down payment (EUR)'), 'LT');
    await user.clear(within(form).getByLabelText('Other loan payments per month (EUR)'));
    await user.click(within(form).getByRole('button', { name: 'Apply' }));

    expect(await within(form).findByRole('alert')).toHaveTextContent('Please correct the marked fields.');
    expect(within(form).getByLabelText('Property price (EUR)')).toHaveAccessibleDescription('Enter the price in euros, e.g. 150000.');
    expect(within(form).getByLabelText('Down payment (EUR)')).toHaveAccessibleDescription('Enter the down payment in euros, e.g. 30000.');
    expect(within(form).getByLabelText('Net monthly income (EUR)')).toHaveAccessibleDescription('Enter your monthly income in euros, e.g. 2500.');
    expect(within(form).getByLabelText('Other loan payments per month (EUR)')).toHaveAccessibleDescription('Enter 0 or more.');
    expect(within(form).getByLabelText('Property price (EUR)')).toHaveAttribute('autocomplete', 'off');
    expect(calls.some((c) => c.url === '/api/mortgages')).toBe(false);
  });

  it('marks a field the API could not read', async () => {
    open({
      'POST /api/mortgages': {
        status: 400,
        body: {
          title: 'One or more validation errors occurred.',
          errors: { request: ['The request field is required.'], '$.downPayment': ['The JSON value could not be converted to System.Decimal. Path: $.downPayment'] },
        },
      },
    });
    const user = userEvent.setup();
    const form = await fillIn(user);
    await user.click(within(form).getByRole('button', { name: 'Apply' }));

    expect(await within(form).findByRole('alert')).toHaveTextContent('Please correct the marked fields.');
    expect(within(form).getByLabelText('Down payment (EUR)')).toHaveAccessibleDescription('Enter a valid value.');
    expect(within(form).queryByText('The request field is required.')).not.toBeInTheDocument();
  });

  it('explains that KYC must be finished first', async () => {
    open({ 'POST /api/mortgages': problem(422, 'KYC_NOT_VERIFIED') });
    const user = userEvent.setup();
    const form = await fillIn(user);
    await user.click(within(form).getByRole('button', { name: 'Apply' }));

    expect(await within(form).findByRole('alert')).toHaveTextContent('Finish verifying your identity (2FA setup) before applying.');
  });

  it('shows other refusals as the API words them', async () => {
    open({ 'POST /api/mortgages': { status: 422, body: { title: 'Refused', detail: 'The account is Frozen; an active account is needed.', code: 'ACCOUNT_NOT_ACTIVE' } } });
    const user = userEvent.setup();
    const form = await fillIn(user);
    await user.click(within(form).getByRole('button', { name: 'Apply' }));

    expect(await within(form).findByRole('alert')).toHaveTextContent('The account is Frozen');
  });

  it('warns when there is no active EUR account', async () => {
    open({ 'GET /api/accounts': { status: 200, body: [{ ...eurAccount, status: 'Frozen' }] } });

    expect(await screen.findByText('You need an active EUR account first.')).toBeInTheDocument();
  });

  it('shows when the accounts cannot be loaded', async () => {
    open({ 'GET /api/accounts': { status: 500, body: { title: 'Accounts are down' } } });

    expect(await screen.findByText('Accounts are down')).toBeInTheDocument();
  });
});
