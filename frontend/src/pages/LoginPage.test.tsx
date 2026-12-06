import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { fakeApi, problem } from '../test/fakeApi';
import { dashboard, loginResult, profile } from '../test/fixtures';
import { renderApp } from '../test/render';

afterEach(() => vi.unstubAllGlobals());

const signedInRoutes = {
  'GET /api/users/me': { status: 200, body: profile },
  'GET /api/dashboard': { status: 200, body: dashboard },
};

async function fillIn(email = 'ona@example.test', password = 'Secret123!') {
  const user = userEvent.setup();
  await user.type(screen.getByLabelText('Email'), email);
  await user.type(screen.getByLabelText('Password'), password);
  return user;
}

describe('login', () => {
  it('sends a signed-out visitor to the login page', () => {
    fakeApi({});
    renderApp('/');
    expect(screen.getByRole('form', { name: 'Sign in' })).toBeInTheDocument();
  });

  it('signs in and shows the dashboard', async () => {
    const calls = fakeApi({ 'POST /api/auth/login': { status: 200, body: loginResult }, ...signedInRoutes });
    renderApp('/login');
    const user = await fillIn();
    await user.click(screen.getByRole('button', { name: 'Sign in' }));

    expect(await screen.findByRole('heading', { name: 'Overview' })).toBeInTheDocument();
    expect(calls[0].body).toEqual({ email: 'ona@example.test', password: 'Secret123!' });
    const dashboardCall = calls.find((c) => c.url === '/api/dashboard');
    expect(dashboardCall?.headers.Authorization).toBe('Bearer test-token');
    expect(sessionStorage.getItem('euroglobe.session')).toContain('test-token');
  });

  it('shows one message for a wrong email or password', async () => {
    fakeApi({ 'POST /api/auth/login': problem(401, 'INVALID_CREDENTIALS') });
    renderApp('/login');
    const user = await fillIn();
    await user.click(screen.getByRole('button', { name: 'Sign in' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Wrong email or password.');
    expect(sessionStorage.getItem('euroglobe.session')).toBeNull();
  });

  it('asks for the authenticator code when 2FA is on, then sends it', async () => {
    const calls = fakeApi({
      'POST /api/auth/login': ({ body }) =>
        (body as { totpCode?: string }).totpCode === '123456' ? { status: 200, body: loginResult } : problem(401, 'TWO_FACTOR_REQUIRED'),
      ...signedInRoutes,
    });
    renderApp('/login');
    const user = await fillIn();
    await user.click(screen.getByRole('button', { name: 'Sign in' }));

    const codeInput = await screen.findByLabelText('Authenticator code');
    expect(screen.getByRole('alert')).toHaveTextContent('Two-factor authentication is on');
    await user.type(codeInput, '12a3456');
    expect(codeInput).toHaveValue('123456');
    await user.click(screen.getByRole('button', { name: 'Sign in' }));

    expect(await screen.findByRole('heading', { name: 'Overview' })).toBeInTheDocument();
    expect(calls[1].body).toEqual({ email: 'ona@example.test', password: 'Secret123!', totpCode: '123456' });
  });

  it('explains a wrong authenticator code', async () => {
    let attempt = 0;
    fakeApi({
      'POST /api/auth/login': () => (attempt++ === 0 ? problem(401, 'TWO_FACTOR_REQUIRED') : problem(401, 'INVALID_TWO_FACTOR_CODE')),
    });
    renderApp('/login');
    const user = await fillIn();
    await user.click(screen.getByRole('button', { name: 'Sign in' }));
    await user.type(await screen.findByLabelText('Authenticator code'), '000000');
    await user.click(screen.getByRole('button', { name: 'Sign in' }));
    await waitFor(() => expect(screen.getByRole('alert')).toHaveTextContent('That code is not valid.'));
  });

  it('uses the API message for other errors', async () => {
    fakeApi({ 'POST /api/auth/login': { status: 400, body: { title: 'Bad', errors: { Email: ['Email is not valid.'] } } } });
    renderApp('/login');
    const user = await fillIn();
    await user.click(screen.getByRole('button', { name: 'Sign in' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Email is not valid.');
  });

  it('says so when the API cannot be reached', async () => {
    fakeApi({});
    renderApp('/login');
    const user = await fillIn();
    await user.click(screen.getByRole('button', { name: 'Sign in' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Cannot reach the server');
  });
});
