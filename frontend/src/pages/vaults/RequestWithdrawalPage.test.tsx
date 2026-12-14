import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { Vault } from '../../api/vaults';
import { fakeApi, problem } from '../../test/fakeApi';
import { loginResult, profile } from '../../test/fixtures';
import { renderApp, signedInAs } from '../../test/render';
import { active, forming, pending, vaultId } from '../../test/vaultFixtures';

afterEach(() => vi.unstubAllGlobals());

type Routes = Parameters<typeof fakeApi>[0];

function open(vault: Vault = active, overrides: Routes = {}) {
  const calls = fakeApi({
    'GET /api/users/me': { status: 200, body: profile },
    [`GET /api/vaults/${vaultId}`]: { status: 200, body: vault },
    [`GET /api/vaults/${vaultId}/withdrawals`]: { status: 200, body: [pending] },
    ...overrides,
  });
  signedInAs(loginResult);
  renderApp(`/vaults/${vaultId}/withdraw`);
  return calls;
}

const sends = (calls: ReturnType<typeof fakeApi>) => calls.filter((c) => c.method === 'POST');

async function fill(form: HTMLElement, { amount = '250,50', toIban = 'lt12 1000 0111 0100 1000', reason = 'Museum tickets', code = '123456' } = {}) {
  const user = userEvent.setup();
  await user.type(within(form).getByLabelText('Amount (EUR)'), amount);
  await user.type(within(form).getByLabelText('To IBAN'), toIban);
  await user.type(within(form).getByLabelText('Reason'), reason);
  await user.type(within(form).getByLabelText('Code from your authenticator app'), code);
  await user.click(within(form).getByRole('button', { name: 'Sign and send the request' }));
}

describe('SCR-18 request a withdrawal', () => {
  it('shows what is available and how many more approvals are needed', async () => {
    open({ ...active, threshold: 3 });

    const form = await screen.findByRole('form', { name: 'Request a withdrawal' });
    expect(within(form).getByText('Available: €950.00')).toBeInTheDocument();
    expect(within(form).getByText(/2 more members have to approve it within 24 hours/)).toBeInTheDocument();
    expect(within(form).getByRole('button', { name: 'Sign and send the request' })).toBeDisabled();
  });

  it('sends the request with the code and returns to the vault, where it waits for approvals', async () => {
    const calls = open(active, {
      [`POST /api/vaults/${vaultId}/withdrawals`]: {
        status: 201,
        body: { id: pending.id, status: 'Pending', approvals: 1, required: 2, expiresAt: pending.expiresAt },
      },
    });

    await fill(await screen.findByRole('form', { name: 'Request a withdrawal' }));

    expect(await screen.findByRole('table', { name: 'Withdrawal requests' })).toHaveTextContent('1 of 2');
    expect(sends(calls)[0].body).toEqual({ amount: 250.5, toIban: 'LT121000011101001000', reason: 'Museum tickets', totpCode: '123456' });
  });

  it('refuses more than is available, without calling the API', async () => {
    const calls = open();
    const form = await screen.findByRole('form', { name: 'Request a withdrawal' });

    await fill(form, { amount: '950.01' });

    expect(within(form).getByText('That is more than the available €950.00.')).toBeInTheDocument();
    expect(sends(calls)).toHaveLength(0);
  });

  it('refuses an amount that is not one, without calling the API', async () => {
    const calls = open();
    const form = await screen.findByRole('form', { name: 'Request a withdrawal' });

    await fill(form, { amount: '0' });

    expect(within(form).getByLabelText('Amount (EUR)')).toHaveAttribute('aria-invalid', 'true');
    expect(sends(calls)).toHaveLength(0);
  });

  it("shows the API's field errors next to their fields", async () => {
    open(active, {
      [`POST /api/vaults/${vaultId}/withdrawals`]: {
        status: 400,
        body: { title: 'Invalid', code: 'VALIDATION_FAILED', errors: { toIban: ["Must be another account than the vault's own."] } },
      },
    });
    const form = await screen.findByRole('form', { name: 'Request a withdrawal' });

    await fill(form);

    expect(await within(form).findByRole('alert')).toHaveTextContent('Please correct the marked fields.');
    expect(within(form).getByLabelText('To IBAN')).toHaveAttribute('aria-invalid', 'true');
  });

  it('turns a wrong code into a readable message and clears it', async () => {
    open(active, { [`POST /api/vaults/${vaultId}/withdrawals`]: problem(403, 'INVALID_TOTP') });
    const form = await screen.findByRole('form', { name: 'Request a withdrawal' });

    await fill(form);

    expect(await within(form).findByRole('alert')).toHaveTextContent('That code is not valid.');
    expect(within(form).getByLabelText('Code from your authenticator app')).toHaveValue('');
  });

  it('explains money that was reserved meanwhile', async () => {
    open(active, { [`POST /api/vaults/${vaultId}/withdrawals`]: problem(422, 'INSUFFICIENT_FUNDS') });
    const form = await screen.findByRole('form', { name: 'Request a withdrawal' });

    await fill(form);

    expect(await within(form).findByRole('alert')).toHaveTextContent("There isn't enough available money in the vault.");
  });

  it('is not offered for a vault that is still forming', async () => {
    open(forming);

    expect(await screen.findByText('Money can be withdrawn once the vault is finalized.')).toBeInTheDocument();
    expect(screen.queryByRole('form', { name: 'Request a withdrawal' })).not.toBeInTheDocument();
  });
});
