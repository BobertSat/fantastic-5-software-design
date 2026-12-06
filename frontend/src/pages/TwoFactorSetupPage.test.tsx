import { screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { fakeApi, problem } from '../test/fakeApi';
import { dashboard, loginResult, profile } from '../test/fixtures';
import { renderApp, signedInAs } from '../test/render';

afterEach(() => vi.unstubAllGlobals());

const setup = { setupKey: 'ABCD EFGH IJKL', otpAuthUri: 'otpauth://totp/EuroGlobe:ona?secret=ABCDEFGHIJKL&issuer=EuroGlobe' };
const base = {
  'GET /api/users/me': { status: 200, body: profile },
  'GET /api/dashboard': { status: 200, body: dashboard },
  'POST /api/auth/2fa/setup': { status: 200, body: setup },
};

function open(routes: Parameters<typeof fakeApi>[0]) {
  const calls = fakeApi(routes);
  signedInAs(loginResult);
  renderApp('/setup-2fa');
  return calls;
}

describe('2FA setup', () => {
  it('shows the QR code and the setup key, then verifies the code and opens the dashboard', async () => {
    const calls = open({ ...base, 'POST /api/auth/2fa/confirm': { status: 200, body: { twoFactorEnabled: true, kycStatus: 'Verified' } } });
    const qr = await screen.findByRole('img', { name: 'QR code for your authenticator app' });
    expect(qr.getAttribute('src')).toMatch(/^data:image\/svg\+xml/);
    expect(screen.getByText('ABCD EFGH IJKL')).toBeInTheDocument();

    const user = userEvent.setup();
    await user.type(screen.getByLabelText('Code from the app'), '12 34 56');
    await user.click(screen.getByRole('button', { name: 'Verify & finish onboarding' }));

    expect(await screen.findByRole('heading', { name: 'Overview' })).toBeInTheDocument();
    expect(calls.find((c) => c.url === '/api/auth/2fa/confirm')?.body).toEqual({ code: '123456' });
  });

  it('explains a wrong code and lets you try again', async () => {
    open({ ...base, 'POST /api/auth/2fa/confirm': problem(422, 'INVALID_TWO_FACTOR_CODE') });
    await screen.findByRole('img', { name: /QR code/ });
    const user = userEvent.setup();
    await user.type(screen.getByLabelText('Code from the app'), '000000');
    await user.click(screen.getByRole('button', { name: 'Verify & finish onboarding' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('That code is not valid.');
    expect(screen.getByRole('button', { name: 'Verify & finish onboarding' })).toBeEnabled();
  });

  it('shows other confirm errors and a connection problem', async () => {
    open({ ...base, 'POST /api/auth/2fa/confirm': problem(409, 'TWO_FACTOR_SETUP_NOT_STARTED', 'Start the setup first') });
    await screen.findByRole('img', { name: /QR code/ });
    const user = userEvent.setup();
    await user.type(screen.getByLabelText('Code from the app'), '123456');
    await user.click(screen.getByRole('button', { name: 'Verify & finish onboarding' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Start the setup first');

    vi.unstubAllGlobals();
    fakeApi({});
    await user.click(screen.getByRole('button', { name: 'Verify & finish onboarding' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Cannot reach the server');
  });

  it('goes to the dashboard when 2FA is already on', async () => {
    open({ ...base, 'POST /api/auth/2fa/setup': problem(409, 'TWO_FACTOR_ALREADY_ENABLED') });
    expect(await screen.findByRole('heading', { name: 'Overview' })).toBeInTheDocument();
  });

  it('shows an error when the setup cannot start', async () => {
    open({ 'GET /api/users/me': { status: 200, body: profile }, 'POST /api/auth/2fa/setup': { status: 500, body: { title: 'Server error' } } });
    expect(await screen.findByRole('alert')).toHaveTextContent('Server error');
    expect(screen.getByRole('button', { name: 'Verify & finish onboarding' })).toBeDisabled();
  });

  it('starts the setup only once, even when React runs effects twice', async () => {
    const calls = fakeApi(base);
    signedInAs(loginResult);
    renderApp('/setup-2fa', { strict: true });
    await screen.findByRole('img', { name: /QR code/ });
    expect(calls.filter((c) => c.url === '/api/auth/2fa/setup')).toHaveLength(1);
  });

  it('offers to try again when the setup fails', async () => {
    let attempt = 0;
    fakeApi({ ...base, 'POST /api/auth/2fa/setup': () => (attempt++ === 0 ? { status: 500, body: { title: 'Server error' } } : { status: 200, body: setup }) });
    signedInAs(loginResult);
    renderApp('/setup-2fa');
    expect(await screen.findByRole('alert')).toHaveTextContent('Server error');
    await userEvent.setup().click(screen.getByRole('button', { name: 'Try again' }));
    expect(await screen.findByRole('img', { name: /QR code/ })).toBeInTheDocument();
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  });

  it('shows a connection problem when the setup cannot start', async () => {
    fakeApi({});
    signedInAs(loginResult);
    renderApp('/setup-2fa');
    expect(await screen.findByRole('alert')).toHaveTextContent('Cannot reach the server');
  });

  it('is where a registered but not yet verified user lands after signing in', async () => {
    fakeApi({ 'POST /api/auth/login': { status: 200, body: { ...loginResult, kycStatus: 'Pending' } }, ...base });
    renderApp('/login');
    const user = userEvent.setup();
    await user.type(screen.getByLabelText('Email'), 'ona@example.test');
    await user.type(screen.getByLabelText('Password'), 'secret123');
    await user.click(screen.getByRole('button', { name: 'Sign in' }));
    expect(await screen.findByRole('heading', { name: 'Set up two-factor authentication' })).toBeInTheDocument();
  });
});

describe('an expired login', () => {
  afterEach(() => vi.useRealTimers());

  it('still sends its token, so the API answers 401 and the user goes back to login', async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-12-06T12:00:00Z'));
    let attempt = 0;
    const calls = fakeApi({
      'GET /api/users/me': { status: 200, body: profile },
      'POST /api/auth/2fa/setup': () => (attempt++ === 0 ? { status: 500, body: { title: 'Server error' } } : problem(401, 'UNAUTHENTICATED')),
    });
    signedInAs({ ...loginResult, expiresAt: '2026-12-06T12:30:00Z' });
    renderApp('/setup-2fa');
    await screen.findByRole('alert');

    vi.setSystemTime(new Date('2026-12-06T13:00:00Z'));
    await userEvent.setup().click(screen.getByRole('button', { name: 'Try again' }));

    expect(await screen.findByRole('form', { name: 'Sign in' })).toBeInTheDocument();
    expect(calls.filter((c) => c.url === '/api/auth/2fa/setup')[1].headers.Authorization).toBe('Bearer test-token');
  });
});
