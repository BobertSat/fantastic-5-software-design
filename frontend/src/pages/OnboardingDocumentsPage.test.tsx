import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { KycDocumentView, LegalType } from '../api/types';
import { fakeApi } from '../test/fakeApi';
import { dashboard, loginResult, profile } from '../test/fixtures';
import { renderApp, signedInAs } from '../test/render';

afterEach(() => vi.unstubAllGlobals());

const pending = { ...profile, kycStatus: 'Pending' as const, twoFactorEnabled: false };

const passport: KycDocumentView = {
  id: 'd1',
  kind: 'IdentityDocument',
  fileName: 'passport.pdf',
  contentType: 'application/pdf',
  sizeBytes: 2048,
  sha256: 'ab'.repeat(32),
  uploadedAt: '2026-12-05T08:00:00Z',
};

function open(legalType: LegalType, documents: KycDocumentView[] = [], overrides: Parameters<typeof fakeApi>[0] = {}, path = '/onboarding/documents') {
  const calls = fakeApi({
    'GET /api/users/me': { status: 200, body: { ...pending, legalType } },
    'GET /api/users/me/documents': { status: 200, body: documents },
    'POST /api/auth/2fa/setup': { status: 200, body: { setupKey: 'ABCD', otpAuthUri: 'otpauth://totp/EuroGlobe:x?secret=ABCD' } },
    ...overrides,
  });
  signedInAs({ ...loginResult, kycStatus: 'Pending' });
  renderApp(path);
  return calls;
}

const pdf = (name = 'passport.pdf', bytes = 2048) => new File([new Uint8Array(bytes)], name, { type: 'application/pdf' });

describe('onboarding documents', () => {
  it('asks each track for its own documents', async () => {
    open('Local');
    expect(await screen.findByRole('form', { name: 'ID card or passport' })).toBeInTheDocument();
    expect(screen.getAllByRole('form')).toHaveLength(1);
  });

  it('asks a foreign resident for the passport and, optionally, the Erasmus proof', async () => {
    open('Foreign');
    expect(await screen.findByRole('form', { name: 'Passport scan' })).toBeInTheDocument();
    const erasmus = screen.getByRole('form', { name: 'Erasmus proof' });
    expect(within(erasmus).getByText('optional')).toBeInTheDocument();
  });

  it('asks a business for the registry extract', async () => {
    open('Business');
    expect(await screen.findByRole('form', { name: 'Certificate: registry extract' })).toBeInTheDocument();
  });

  it('uploads the file as multipart form data, shows it as OK and then lets the user continue to 2FA', async () => {
    let listed: KycDocumentView[] = [];
    const calls = open('Local', [], {
      'GET /api/users/me/documents': () => ({ status: 200, body: listed }),
      'POST /api/users/me/documents': () => {
        listed = [passport];
        return { status: 201, body: passport };
      },
    });
    const slot = await screen.findByRole('form', { name: 'ID card or passport' });
    const next = screen.getByRole('button', { name: 'Next: Set up 2FA' });
    expect(next).toBeDisabled();
    expect(within(slot).getByText('Not uploaded')).toBeInTheDocument();

    const user = userEvent.setup();
    await user.upload(within(slot).getByLabelText('ID card or passport file'), pdf());
    await user.click(within(slot).getByRole('button', { name: 'Upload' }));

    expect(await within(slot).findByRole('status')).toHaveTextContent('passport.pdf OK');
    const upload = calls.find((c) => c.method === 'POST');
    expect(upload?.headers['Content-Type']).toBeUndefined();
    expect(upload?.headers.Authorization).toBe('Bearer test-token');
    const body = upload?.body as FormData;
    expect(body.get('kind')).toBe('IdentityDocument');
    expect((body.get('file') as File).name).toBe('passport.pdf');
    expect((within(slot).getByLabelText('ID card or passport file') as HTMLInputElement).files).toHaveLength(0);
    expect(within(slot).getByRole('button', { name: 'Replace' })).toBeInTheDocument();

    await user.click(next);
    expect(await screen.findByRole('heading', { name: 'Set up two-factor authentication' })).toBeInTheDocument();
  });

  it('does not need the optional Erasmus proof to continue', async () => {
    open('Foreign', [passport]);
    expect(await screen.findByRole('button', { name: 'Next: Set up 2FA' })).toBeEnabled();
  });

  it('catches a missing, wrong or too big file without calling the API', async () => {
    const calls = open('Local');
    const slot = await screen.findByRole('form', { name: 'ID card or passport' });
    const user = userEvent.setup({ applyAccept: false });
    const input = within(slot).getByLabelText('ID card or passport file');
    const upload = within(slot).getByRole('button', { name: 'Upload' });

    await user.click(upload);
    expect(within(slot).getByRole('alert')).toHaveTextContent('Choose a file.');

    await user.upload(input, new File(['hi'], 'notes.txt', { type: 'text/plain' }));
    await user.click(upload);
    expect(within(slot).getByRole('alert')).toHaveTextContent('Only PDF, JPG and PNG files are accepted.');

    await user.upload(input, pdf('scan.PDF', 5 * 1024 * 1024 + 1));
    await user.click(upload);
    expect(within(slot).getByRole('alert')).toHaveTextContent('Upload a file of at most 5 MB.');

    expect(calls.some((c) => c.method === 'POST')).toBe(false);
  });

  it("shows the API's reason when it refuses the file", async () => {
    open('Local', [], {
      'POST /api/users/me/documents': {
        status: 400,
        body: { title: 'Invalid', code: 'VALIDATION_FAILED', errors: { file: ['Only PDF, JPG and PNG files are accepted.'] } },
      },
    });
    const slot = await screen.findByRole('form', { name: 'ID card or passport' });
    const user = userEvent.setup();
    await user.upload(within(slot).getByLabelText('ID card or passport file'), pdf('fake.pdf'));
    await user.click(within(slot).getByRole('button', { name: 'Upload' }));
    expect(await within(slot).findByRole('alert')).toHaveTextContent('Only PDF, JPG and PNG files are accepted.');
  });

  it('is where a registered but not yet verified user lands after signing in', async () => {
    fakeApi({
      'POST /api/auth/login': { status: 200, body: { ...loginResult, kycStatus: 'Pending' } },
      'GET /api/users/me': { status: 200, body: pending },
      'GET /api/users/me/documents': { status: 200, body: [] },
    });
    renderApp('/login');
    const user = userEvent.setup();
    await user.type(screen.getByLabelText('Email'), 'ona@example.test');
    await user.type(screen.getByLabelText('Password'), 'secret123');
    await user.click(screen.getByRole('button', { name: 'Sign in' }));
    expect(await screen.findByRole('heading', { name: 'Upload your documents' })).toBeInTheDocument();
  });

  it('sends a pending user who opens the 2FA setup directly back here, without starting the setup', async () => {
    const calls = open('Local', [], {}, '/setup-2fa');
    // While it checks, the 2FA page isn't shown at all, so it doesn't flash before the redirect.
    expect(screen.queryByRole('heading', { name: 'Set up two-factor authentication' })).not.toBeInTheDocument();
    expect(await screen.findByRole('heading', { name: 'Upload your documents' })).toBeInTheDocument();
    expect(calls.some((c) => c.url === '/api/auth/2fa/setup')).toBe(false);
  });

  it('lets a pending user with the documents set up 2FA, shown as step 3', async () => {
    open('Local', [passport], {}, '/setup-2fa');
    expect(await screen.findByRole('img', { name: 'QR code for your authenticator app' })).toBeInTheDocument();
    expect(screen.getByText('Step 3 of 3')).toBeInTheDocument();
  });

  it('sends a user who is already verified to the dashboard', async () => {
    open('Local', [], {
      'GET /api/users/me': { status: 200, body: profile },
      'GET /api/dashboard': { status: 200, body: dashboard },
    });
    expect(await screen.findByRole('heading', { name: 'Overview' })).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: 'Upload your documents' })).not.toBeInTheDocument();
  });

  it('keeps a pending user in onboarding: any other page leads back to the documents step', async () => {
    const calls = open('Local', [], {}, '/investments');
    expect(await screen.findByRole('heading', { name: 'Upload your documents' })).toBeInTheDocument();
    // The bank's links are hidden until onboarding is done.
    expect(screen.queryByRole('link', { name: 'Investments' })).not.toBeInTheDocument();
    expect(calls.some((c) => c.url.startsWith('/api/investments'))).toBe(false);
  });

  it('lets the user into the bank once 2FA has verified them', async () => {
    open('Local', [passport], {
      'POST /api/auth/2fa/confirm': { status: 200, body: { twoFactorEnabled: true, kycStatus: 'Verified' } },
      'GET /api/dashboard': { status: 200, body: dashboard },
    }, '/setup-2fa');
    const user = userEvent.setup();
    await user.type(await screen.findByLabelText('Code from the app'), '123456');
    await user.click(screen.getByRole('button', { name: 'Verify & finish onboarding' }));
    expect(await screen.findByRole('heading', { name: 'Overview' })).toBeInTheDocument();
    expect(JSON.parse(sessionStorage.getItem('euroglobe.session') ?? '{}').kycStatus).toBe('Verified');
    // The bank's menu is back (its first group is open on the Overview).
    expect(screen.getByRole('link', { name: 'Accounts' })).toBeInTheDocument();
  });

  it('sends a verified user who opens the 2FA setup straight to the dashboard, without starting the setup', async () => {
    const calls = fakeApi({ 'GET /api/users/me': { status: 200, body: profile }, 'GET /api/dashboard': { status: 200, body: dashboard } });
    signedInAs(loginResult);
    renderApp('/setup-2fa');
    expect(screen.queryByText('Loading…')).not.toBeInTheDocument();
    expect(await screen.findByRole('heading', { name: 'Overview' })).toBeInTheDocument();
    expect(calls.some((c) => c.url.startsWith('/api/auth/2fa'))).toBe(false);
  });

  it('also skips the setup page for an older login that does not know the status yet, once it sees 2FA is on', async () => {
    const calls = fakeApi({
      'GET /api/users/me': { status: 200, body: profile },
      'GET /api/users/me/documents': { status: 200, body: [passport] },
      'GET /api/dashboard': { status: 200, body: dashboard },
    });
    sessionStorage.setItem('euroglobe.session', JSON.stringify({ token: loginResult.token, expiresAt: loginResult.expiresAt }));
    renderApp('/setup-2fa');
    expect(await screen.findByRole('heading', { name: 'Overview' })).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: 'Set up two-factor authentication' })).not.toBeInTheDocument();
    expect(calls.some((c) => c.url.startsWith('/api/auth/2fa'))).toBe(false);
  });

  it('sends the user back to the documents when the server says they are missing at the 2FA confirm', async () => {
    // The page's own check passed (e.g. a document was there a moment ago), but the server decides (ADR-S004).
    open('Local', [passport], {
      'POST /api/auth/2fa/confirm': { status: 422, body: { title: 'Upload the required documents first: IdentityDocument.', code: 'KYC_DOCUMENTS_MISSING' } },
    }, '/setup-2fa');
    const user = userEvent.setup();
    await user.type(await screen.findByLabelText('Code from the app'), '123456');
    await user.click(screen.getByRole('button', { name: 'Verify & finish onboarding' }));
    expect(await screen.findByRole('heading', { name: 'Upload your documents' })).toBeInTheDocument();
    expect(JSON.parse(sessionStorage.getItem('euroglobe.session') ?? '{}').kycStatus).toBe('Pending');
  });

  it('does not treat a rejected user as verified on the document step', async () => {
    open('Local', [], { 'GET /api/users/me': { status: 200, body: { ...pending, kycStatus: 'Rejected' } } });
    // The upload slots appear only once the profile is loaded, i.e. after the page decided the user isn't verified.
    expect(await screen.findByRole('form', { name: 'ID card or passport' })).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: 'Overview' })).not.toBeInTheDocument();
    expect(JSON.parse(sessionStorage.getItem('euroglobe.session') ?? '{}').kycStatus).toBe('Pending');
  });

  it('shows a connection problem', async () => {
    fakeApi({});
    signedInAs(loginResult);
    renderApp('/onboarding/documents');
    expect(await screen.findByRole('alert')).toHaveTextContent('Cannot reach the server');
  });
});
