import { screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { fakeApi, problem } from '../test/fakeApi';
import { loginResult, profile } from '../test/fixtures';
import { renderApp, signedInAs } from '../test/render';
import { buildRequest } from './RegisterPage';

afterEach(() => vi.unstubAllGlobals());

const pending = { ...loginResult, kycStatus: 'Pending' as const };
const setupRoutes = {
  'GET /api/users/me': { status: 200, body: { ...profile, kycStatus: 'Pending', twoFactorEnabled: false } },
  'POST /api/auth/2fa/setup': { status: 200, body: { setupKey: 'ABCD EFGH', otpAuthUri: 'otpauth://totp/EuroGlobe:x?secret=ABCDEFGH' } },
  'GET /api/users/me/documents': { status: 200, body: [] },
};

async function fillLocal(user: ReturnType<typeof userEvent.setup>) {
  await user.type(screen.getByLabelText('Full name'), 'Jonas Kazlauskas');
  await user.type(screen.getByLabelText('Personal code'), '39405120001');
  await user.type(screen.getByLabelText('Document number'), 'AB123456');
  await user.type(screen.getByLabelText('Email'), 'jonas@example.test');
  await user.type(screen.getByLabelText('Password'), 'secret123');
  await user.click(screen.getByLabelText(/I consent/));
}

describe('register', () => {
  it('is reachable from the login page', async () => {
    fakeApi({});
    renderApp('/login');
    await userEvent.setup().click(screen.getByRole('link', { name: 'Create an account' }));
    expect(screen.getByRole('form', { name: 'Register' })).toBeInTheDocument();
  });

  it('registers a local citizen, signs in and goes to the document upload', async () => {
    const calls = fakeApi({
      'POST /api/users/register': { status: 201, body: { userId: pending.userId, kycStatus: 'Pending', rejectionReasons: [] } },
      'POST /api/auth/login': { status: 200, body: pending },
      ...setupRoutes,
    });
    renderApp('/register');
    const user = userEvent.setup();
    await fillLocal(user);
    await user.click(screen.getByRole('button', { name: 'Create account' }));

    expect(await screen.findByRole('heading', { name: 'Upload your documents' })).toBeInTheDocument();
    expect(calls[0].body).toEqual({
      legalType: 'Local',
      fullName: 'Jonas Kazlauskas',
      email: 'jonas@example.test',
      password: 'secret123',
      country: 'LT',
      kyc: { documentType: 'IdCard', documentNumber: 'AB123456', consent: true },
      local: { personalCode: '39405120001' },
    });
    expect(calls[1].body).toEqual({ email: 'jonas@example.test', password: 'secret123' });
  });

  it('shows the API field errors next to the fields', async () => {
    fakeApi({
      'POST /api/users/register': {
        status: 400,
        body: {
          title: 'One or more validation errors occurred.',
          code: 'VALIDATION_FAILED',
          errors: { 'local.personalCode': ['Not a valid Lithuanian personal code.'], 'kyc.consent': ['You must consent.'] },
        },
      },
    });
    renderApp('/register');
    const user = userEvent.setup();
    await user.click(screen.getByRole('button', { name: 'Create account' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Please fix the highlighted fields.');
    expect(screen.getByLabelText('Personal code')).toHaveAttribute('aria-invalid', 'true');
    expect(screen.getByText('Not a valid Lithuanian personal code.')).toBeInTheDocument();
    expect(screen.getByText('You must consent.')).toBeInTheDocument();
  });

  it('says when the email is already registered', async () => {
    fakeApi({ 'POST /api/users/register': problem(409, 'EMAIL_TAKEN') });
    renderApp('/register');
    const user = userEvent.setup();
    await fillLocal(user);
    await user.click(screen.getByRole('button', { name: 'Create account' }));
    expect(await screen.findByText(/already exists/)).toBeInTheDocument();
    expect(screen.getByLabelText('Email')).toHaveAttribute('aria-invalid', 'true');
  });

  it('shows the reasons when KYC rejects the application', async () => {
    const calls = fakeApi({
      'POST /api/users/register': { status: 201, body: { userId: 'u', kycStatus: 'Rejected', rejectionReasons: ['Document could not be verified.'] } },
    });
    renderApp('/register');
    const user = userEvent.setup();
    await fillLocal(user);
    await user.click(screen.getByRole('button', { name: 'Create account' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Document could not be verified.');
    expect(calls).toHaveLength(1);
  });

  it('shows other errors and a connection problem', async () => {
    fakeApi({ 'POST /api/users/register': { status: 500, body: { title: 'Server error' } } });
    renderApp('/register');
    const user = userEvent.setup();
    await user.click(screen.getByRole('button', { name: 'Create account' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Server error');

    vi.unstubAllGlobals();
    fakeApi({});
    await user.click(screen.getByRole('button', { name: 'Create account' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Cannot reach the server');
  });

  it('switches tracks: foreign residents and businesses get their own fields and documents', async () => {
    fakeApi({});
    renderApp('/register');
    const user = userEvent.setup();

    await user.click(screen.getByLabelText('Foreign resident'));
    expect(screen.getByLabelText('Nationality')).toBeInTheDocument();
    expect(screen.getByLabelText('University')).toBeInTheDocument();
    await user.click(screen.getByLabelText('Resident'));
    expect(screen.getByLabelText('University (optional)')).toBeInTheDocument();
    expect(screen.getByLabelText('Document type')).toHaveValue('Passport');
    await user.selectOptions(screen.getByLabelText('Document type'), 'ResidencePermit');
    expect(screen.getByLabelText('Document type')).toHaveValue('ResidencePermit');

    await user.click(screen.getByLabelText('Business'));
    expect(screen.getByLabelText('Company name')).toBeInTheDocument();
    expect(screen.getByLabelText("Representative's personal code")).toBeInTheDocument();
    expect(screen.getByLabelText('Document type')).toHaveValue('RegistryExtract');
    expect(screen.queryByLabelText('Personal code')).not.toBeInTheDocument();
  });

  it('sends a signed-in user to the dashboard', () => {
    fakeApi({ 'GET /api/users/me': { status: 200, body: profile }, 'GET /api/dashboard': { status: 503, body: {} } });
    signedInAs(loginResult);
    renderApp('/register');
    expect(screen.queryByRole('form', { name: 'Register' })).not.toBeInTheDocument();
  });
});

describe('buildRequest', () => {
  const form = {
    fullName: ' Ana ',
    email: 'a@example.test',
    password: 'secret123',
    country: 'LT',
    phone: '',
    address: '  ',
    documentNumber: 'X123',
    personalCode: '',
    nationality: 'ES',
    university: '',
    taxCountry: 'ES',
    companyName: 'Baltic UAB',
    registrationCode: '305891234',
    vatNumber: '',
    industryCode: '62.01',
    representativePersonalCode: '38801020007',
  };

  it('sends only the chosen track, and leaves out empty optional fields', () => {
    const foreign = buildRequest('Foreign', form, 'Passport', 'Resident', true);
    expect(foreign.local).toBeUndefined();
    expect(foreign.business).toBeUndefined();
    expect(foreign.phone).toBeUndefined();
    expect(foreign.address).toBeUndefined();
    expect(foreign.foreign).toEqual({ nationality: 'ES', status: 'Resident', university: undefined, taxCountry: 'ES' });

    const erasmus = buildRequest('Foreign', form, 'Passport', 'ErasmusStudent', true);
    expect(erasmus.foreign?.university).toBe('');

    const business = buildRequest('Business', form, 'RegistryExtract', 'Resident', true);
    expect(business.business).toEqual({
      companyName: 'Baltic UAB',
      registrationCode: '305891234',
      vatNumber: undefined,
      industryCode: '62.01',
      representativePersonalCode: '38801020007',
    });
    expect(business.foreign).toBeUndefined();
  });
});
