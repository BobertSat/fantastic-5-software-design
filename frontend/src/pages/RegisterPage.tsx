import { useState, type FormEvent } from 'react';
import { Link, Navigate } from 'react-router-dom';
import { ApiError } from '../api/client';
import { login, register } from '../api/endpoints';
import type { DocumentType, LegalType, RegisterRequest, ResidentStatus } from '../api/types';
import { useAuth } from '../auth/AuthContext';
import { Logo } from '../components/Logo';
import { TextField } from '../components/TextField';

// SCR-01A/B/C: one form with a track switch. The API runs the (mocked) KYC checks and answers Pending or
// Rejected (ADR-S003). Pending users are signed in and sent to upload their documents, then to the 2FA setup
// (SCR-02), which verifies them.

const tracks: { type: LegalType; label: string }[] = [
  { type: 'Local', label: 'Local citizen' },
  { type: 'Foreign', label: 'Foreign resident' },
  { type: 'Business', label: 'Business' },
];

const documentTypes: Record<LegalType, { type: DocumentType; label: string }[]> = {
  Local: [
    { type: 'IdCard', label: 'ID card' },
    { type: 'Passport', label: 'Passport' },
  ],
  Foreign: [
    { type: 'Passport', label: 'Passport' },
    { type: 'ResidencePermit', label: 'Residence permit' },
  ],
  Business: [{ type: 'RegistryExtract', label: 'Registry extract' }],
};

const emptyForm = {
  fullName: '',
  email: '',
  password: '',
  country: 'LT',
  phone: '',
  address: '',
  documentNumber: '',
  personalCode: '',
  nationality: '',
  university: '',
  taxCountry: '',
  companyName: '',
  registrationCode: '',
  vatNumber: '',
  industryCode: '',
  representativePersonalCode: '',
};

type Form = typeof emptyForm;

export function buildRequest(
  legalType: LegalType,
  form: Form,
  documentType: DocumentType,
  status: ResidentStatus,
  consent: boolean,
): RegisterRequest {
  const optional = (value: string) => (value.trim() === '' ? undefined : value.trim());
  const request: RegisterRequest = {
    legalType,
    fullName: form.fullName,
    email: form.email,
    password: form.password,
    country: form.country,
    phone: optional(form.phone),
    address: optional(form.address),
    kyc: { documentType, documentNumber: form.documentNumber, consent },
  };
  if (legalType === 'Local') {
    request.local = { personalCode: form.personalCode };
  } else if (legalType === 'Foreign') {
    request.foreign = {
      nationality: form.nationality,
      status,
      university: status === 'ErasmusStudent' ? form.university : optional(form.university),
      taxCountry: form.taxCountry,
    };
  } else {
    request.business = {
      companyName: form.companyName,
      registrationCode: form.registrationCode,
      vatNumber: optional(form.vatNumber),
      industryCode: optional(form.industryCode),
      representativePersonalCode: form.representativePersonalCode,
    };
  }
  return request;
}

export function RegisterPage() {
  const { session, signIn } = useAuth();
  const [legalType, setLegalType] = useState<LegalType>('Local');
  const [form, setForm] = useState<Form>(emptyForm);
  const [documentType, setDocumentType] = useState<DocumentType>('IdCard');
  const [status, setStatus] = useState<ResidentStatus>('ErasmusStudent');
  const [consent, setConsent] = useState(false);
  const [fieldErrors, setFieldErrors] = useState<Record<string, string[]>>({});
  const [error, setError] = useState<string | null>(null);
  const [rejection, setRejection] = useState<string[] | null>(null);
  const [busy, setBusy] = useState(false);
  const [target, setTarget] = useState('/');

  if (session) {
    return <Navigate to={target} replace />;
  }

  const set = (field: keyof Form) => (value: string) => setForm((f) => ({ ...f, [field]: value }));
  const errorsFor = (key: string) => fieldErrors[key];

  function chooseTrack(type: LegalType) {
    setLegalType(type);
    setDocumentType(documentTypes[type][0].type);
    setFieldErrors({});
  }

  async function submit(event: FormEvent) {
    event.preventDefault();
    setError(null);
    setFieldErrors({});
    setRejection(null);
    setBusy(true);
    try {
      const result = await register(buildRequest(legalType, form, documentType, status, consent));
      if (result.kycStatus === 'Rejected') {
        setRejection(result.rejectionReasons);
        return;
      }
      // Registered and Pending: sign in with the same details, then upload the documents and set up 2FA.
      const signedIn = await login({ email: form.email, password: form.password });
      setTarget('/onboarding/documents');
      signIn(signedIn);
    } catch (e) {
      if (e instanceof ApiError && e.code === 'EMAIL_TAKEN') {
        setFieldErrors({ email: ['An account with this email already exists. Sign in instead.'] });
      } else if (e instanceof ApiError && Object.keys(e.fields).length > 0) {
        setFieldErrors(e.fields);
        setError('Please fix the highlighted fields.');
      } else {
        setError(e instanceof ApiError ? e.message : 'Cannot reach the server. Is the API running?');
      }
    } finally {
      setBusy(false);
    }
  }

  return (
    <main className="auth-page">
      <form className="card auth-card wide" onSubmit={submit} aria-label="Register" noValidate>
        <div className="auth-logo">
          <Logo size="medium" />
        </div>
        <h1>Open an account</h1>

        <fieldset className="tracks">
          <legend>I am a</legend>
          {tracks.map((t) => (
            <label key={t.type} className={legalType === t.type ? 'track selected' : 'track'}>
              <input type="radio" name="legalType" checked={legalType === t.type} onChange={() => chooseTrack(t.type)} />
              {t.label}
            </label>
          ))}
        </fieldset>

        {legalType === 'Business' && (
          <>
            <h2>Company</h2>
            <TextField label="Company name" value={form.companyName} onChange={set('companyName')} errors={errorsFor('business.companyName')} />
            <TextField
              label="Company code"
              hint="9 digits"
              inputMode="numeric"
              value={form.registrationCode}
              onChange={set('registrationCode')}
              errors={errorsFor('business.registrationCode')}
            />
            <TextField label="VAT number (optional)" hint="e.g. LT100014234511" value={form.vatNumber} onChange={set('vatNumber')} errors={errorsFor('business.vatNumber')} />
            <TextField label="Industry code (optional)" hint="NACE, e.g. 62.01" value={form.industryCode} onChange={set('industryCode')} errors={errorsFor('business.industryCode')} />
          </>
        )}

        <h2>{legalType === 'Business' ? 'Legal representative' : 'About you'}</h2>
        <TextField label="Full name" autoComplete="name" value={form.fullName} onChange={set('fullName')} errors={errorsFor('fullName')} />
        {legalType === 'Local' && (
          <TextField label="Personal code" inputMode="numeric" value={form.personalCode} onChange={set('personalCode')} errors={errorsFor('local.personalCode')} />
        )}
        {legalType === 'Business' && (
          <TextField
            label="Representative's personal code"
            inputMode="numeric"
            value={form.representativePersonalCode}
            onChange={set('representativePersonalCode')}
            errors={errorsFor('business.representativePersonalCode')}
          />
        )}
        {legalType === 'Foreign' && (
          <>
            <TextField label="Nationality" hint="2-letter code, e.g. ES" maxLength={2} value={form.nationality} onChange={set('nationality')} errors={errorsFor('foreign.nationality')} />
            <fieldset className="inline">
              <legend>Status</legend>
              <label>
                <input type="radio" name="status" checked={status === 'ErasmusStudent'} onChange={() => setStatus('ErasmusStudent')} /> Erasmus student
              </label>
              <label>
                <input type="radio" name="status" checked={status === 'Resident'} onChange={() => setStatus('Resident')} /> Resident
              </label>
            </fieldset>
            <TextField
              label={status === 'ErasmusStudent' ? 'University' : 'University (optional)'}
              value={form.university}
              onChange={set('university')}
              errors={errorsFor('foreign.university')}
            />
            <TextField label="Tax residence" hint="2-letter code, e.g. ES" maxLength={2} value={form.taxCountry} onChange={set('taxCountry')} errors={errorsFor('foreign.taxCountry')} />
          </>
        )}
        <TextField label="Country of residence" hint="2-letter code, e.g. LT" maxLength={2} value={form.country} onChange={set('country')} errors={errorsFor('country')} />
        <TextField label="Phone (optional)" type="tel" autoComplete="tel" value={form.phone} onChange={set('phone')} errors={errorsFor('phone')} />
        <TextField label="Address (optional)" autoComplete="street-address" value={form.address} onChange={set('address')} errors={errorsFor('address')} />

        <h2>Identity document</h2>
        <label>
          Document type
          <select value={documentType} onChange={(e) => setDocumentType(e.target.value as DocumentType)}>
            {documentTypes[legalType].map((d) => (
              <option key={d.type} value={d.type}>
                {d.label}
              </option>
            ))}
          </select>
          {errorsFor('kyc.documentType') && <span className="field-error">{errorsFor('kyc.documentType')!.join(' ')}</span>}
        </label>
        <TextField label="Document number" value={form.documentNumber} onChange={set('documentNumber')} errors={errorsFor('kyc.documentNumber')} />

        <h2>Sign-in details</h2>
        <TextField label="Email" type="email" autoComplete="email" value={form.email} onChange={set('email')} errors={errorsFor('email')} />
        <TextField
          label="Password"
          type="password"
          autoComplete="new-password"
          hint="At least 8 characters, with a letter and a digit"
          value={form.password}
          onChange={set('password')}
          errors={errorsFor('password')}
        />

        <label className="checkbox">
          <input type="checkbox" checked={consent} onChange={(e) => setConsent(e.target.checked)} />
          I consent to the KYC/AML checks and accept the Terms of Service
        </label>
        {errorsFor('kyc.consent') && <p className="field-error">{errorsFor('kyc.consent')!.join(' ')}</p>}

        {rejection && (
          <div className="error" role="alert">
            <p>We could not verify your identity:</p>
            <ul>
              {rejection.map((r) => (
                <li key={r}>{r}</li>
              ))}
            </ul>
          </div>
        )}
        {error && (
          <p className="error" role="alert">
            {error}
          </p>
        )}
        <button type="submit" disabled={busy}>
          {busy ? 'Creating your account…' : 'Create account'}
        </button>
        <p className="muted switch">
          Already have an account? <Link to="/login">Sign in</Link>
        </p>
      </form>
    </main>
  );
}
