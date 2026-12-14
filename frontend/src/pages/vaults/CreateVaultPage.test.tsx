import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { fakeApi, problem } from '../../test/fakeApi';
import { loginResult, profile } from '../../test/fixtures';
import { renderApp, signedInAs } from '../../test/render';
import { forming, rasa, tomas } from '../../test/vaultFixtures';

afterEach(() => vi.unstubAllGlobals());

type Routes = Parameters<typeof fakeApi>[0];

function open(overrides: Routes = {}) {
  const calls = fakeApi({
    'GET /api/users/me': { status: 200, body: profile },
    [`GET /api/vaults/${forming.id}`]: { status: 200, body: forming },
    ...overrides,
  });
  signedInAs(loginResult);
  renderApp('/vaults/new');
  return calls;
}

const creates = (calls: ReturnType<typeof fakeApi>) => calls.filter((c) => c.method === 'POST' && c.url === '/api/vaults');

describe('SCR-15 create a vault', () => {
  it('creates a EUR vault with the threshold and invitees, then opens it', async () => {
    const calls = open({ 'POST /api/vaults': { status: 201, body: forming } });
    const user = userEvent.setup();
    const form = await screen.findByRole('form', { name: 'Create a vault' });
    expect(within(form).getByLabelText('Approvals needed to pay out')).toHaveValue('2');

    await user.type(within(form).getByLabelText('Vault name'), '  Family trip ');
    await user.selectOptions(within(form).getByLabelText('Approvals needed to pay out'), '3');
    await user.type(within(form).getByLabelText('Member ids to invite (optional)'), `${rasa}\n ${tomas.toUpperCase()} `);
    await user.click(within(form).getByRole('button', { name: 'Create vault' }));

    await vi.waitFor(() => expect(creates(calls)).toHaveLength(1));
    expect(creates(calls)[0].body).toEqual({ name: 'Family trip', currency: 'EUR', members: [rasa, tomas], threshold: 3 });
    expect(await screen.findByRole('region', { name: 'Members' })).toBeInTheDocument();
  });

  it('can be created without invitees', async () => {
    const calls = open({ 'POST /api/vaults': { status: 201, body: forming } });
    const user = userEvent.setup();
    const form = await screen.findByRole('form', { name: 'Create a vault' });

    await user.type(within(form).getByLabelText('Vault name'), 'Garden');
    await user.click(within(form).getByRole('button', { name: 'Create vault' }));

    await vi.waitFor(() => expect(creates(calls)).toHaveLength(1));
    expect(creates(calls)[0].body).toMatchObject({ members: [] });
  });

  it('refuses a member id that is not one, without calling the API', async () => {
    const calls = open();
    const user = userEvent.setup();
    const form = await screen.findByRole('form', { name: 'Create a vault' });

    await user.type(within(form).getByLabelText('Vault name'), 'Garden');
    await user.type(within(form).getByLabelText('Member ids to invite (optional)'), `${rasa}\nona@example.test`);
    await user.click(within(form).getByRole('button', { name: 'Create vault' }));

    expect(within(form).getByLabelText('Member ids to invite (optional)')).toHaveAttribute('aria-invalid', 'true');
    expect(within(form).getByText(/Enter a member id like/)).toBeInTheDocument();
    expect(creates(calls)).toHaveLength(0);
  });

  it("shows the API's field errors next to their fields", async () => {
    open({
      'POST /api/vaults': {
        status: 400,
        body: {
          title: 'Invalid',
          code: 'VALIDATION_FAILED',
          errors: { name: ['Must be 1 to 100 characters.'], members: ["Don't list yourself: the creator is added as the admin."] },
        },
      },
    });
    const user = userEvent.setup();
    const form = await screen.findByRole('form', { name: 'Create a vault' });

    await user.click(within(form).getByRole('button', { name: 'Create vault' }));

    expect(await within(form).findByRole('alert')).toHaveTextContent('Please correct the marked fields.');
    expect(within(form).getByLabelText('Vault name')).toHaveAttribute('aria-invalid', 'true');
    expect(within(form).getByText(/Don't list yourself/)).toBeInTheDocument();
  });

  it('turns a refusal code into a readable message', async () => {
    open({ 'POST /api/vaults': problem(422, 'MAX_MEMBERS_REACHED') });
    const user = userEvent.setup();
    const form = await screen.findByRole('form', { name: 'Create a vault' });

    await user.type(within(form).getByLabelText('Vault name'), 'Garden');
    await user.click(within(form).getByRole('button', { name: 'Create vault' }));

    expect(await within(form).findByRole('alert')).toHaveTextContent('The vault has as many members as it can have.');
  });

  it('cancels back to the vault list', async () => {
    open();
    const form = await screen.findByRole('form', { name: 'Create a vault' });

    expect(within(form).getByRole('link', { name: 'Cancel' })).toHaveAttribute('href', '/vaults');
  });
});
