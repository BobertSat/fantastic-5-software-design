import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { fakeApi, problem } from '../../test/fakeApi';
import { loginResult, profile } from '../../test/fixtures';
import { renderApp, signedInAs } from '../../test/render';
import { forming } from '../../test/vaultFixtures';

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
    await user.type(within(form).getByLabelText('E-mails of the members to invite (optional)'), 'laura.m@euroglobe.lt\n tomas.v@euroglobe.lt ');
    await user.click(within(form).getByRole('button', { name: 'Create vault' }));

    await vi.waitFor(() => expect(creates(calls)).toHaveLength(1));
    expect(creates(calls)[0].body).toEqual({
      name: 'Family trip',
      currency: 'EUR',
      memberEmails: ['laura.m@euroglobe.lt', 'tomas.v@euroglobe.lt'],
      threshold: 3,
    });
    expect(await screen.findByRole('region', { name: 'Members' })).toBeInTheDocument();
  });

  it('can be created without invitees', async () => {
    const calls = open({ 'POST /api/vaults': { status: 201, body: forming } });
    const user = userEvent.setup();
    const form = await screen.findByRole('form', { name: 'Create a vault' });

    await user.type(within(form).getByLabelText('Vault name'), 'Garden');
    await user.click(within(form).getByRole('button', { name: 'Create vault' }));

    await vi.waitFor(() => expect(creates(calls)).toHaveLength(1));
    expect(creates(calls)[0].body).toMatchObject({ memberEmails: [] });
  });

  it('refuses something that is not an e-mail, without calling the API', async () => {
    const calls = open();
    const user = userEvent.setup();
    const form = await screen.findByRole('form', { name: 'Create a vault' });

    await user.type(within(form).getByLabelText('Vault name'), 'Garden');
    await user.type(within(form).getByLabelText('E-mails of the members to invite (optional)'), 'laura.m@euroglobe.lt\nlaura');
    await user.click(within(form).getByRole('button', { name: 'Create vault' }));

    expect(within(form).getByLabelText('E-mails of the members to invite (optional)')).toHaveAttribute('aria-invalid', 'true');
    expect(within(form).getByText(/Enter an e-mail like/)).toBeInTheDocument();
    expect(creates(calls)).toHaveLength(0);
  });

  it('shows an e-mail with no verified customer next to the members field', async () => {
    open({
      'POST /api/vaults': {
        status: 400,
        body: {
          title: 'Invalid',
          code: 'VALIDATION_FAILED',
          errors: { memberEmails: ['There is no verified EuroGlobe customer with the e-mail ghost@example.com.'] },
        },
      },
    });
    const user = userEvent.setup();
    const form = await screen.findByRole('form', { name: 'Create a vault' });

    await user.type(within(form).getByLabelText('Vault name'), 'Garden');
    await user.type(within(form).getByLabelText('E-mails of the members to invite (optional)'), 'ghost@example.com');
    await user.click(within(form).getByRole('button', { name: 'Create vault' }));

    expect(await within(form).findByText(/no verified EuroGlobe customer with the e-mail ghost@example.com/)).toBeInTheDocument();
    expect(within(form).getByLabelText('E-mails of the members to invite (optional)')).toHaveAttribute('aria-invalid', 'true');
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
