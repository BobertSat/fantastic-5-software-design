import QRCode from 'qrcode';
import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react';
import { Navigate, useNavigate } from 'react-router-dom';
import { ApiError } from '../api/client';
import { beginTwoFactorSetup, confirmTwoFactorSetup } from '../api/endpoints';
import { useAuth } from '../auth/AuthContext';
import { nextOnboardingStep } from './OnboardingDocumentsPage';

// SCR-02: scan the QR code (or type the key) into an authenticator app, then enter the first code.
// Confirming turns 2FA on and makes a Pending user Verified, which also opens their EUR account (ADR-S004).
export function TwoFactorSetupPage() {
  const navigate = useNavigate();
  const { session, markVerified } = useAuth();
  // Verified only ever happens through this setup (ADR-S004), so a verified login has nothing to do here.
  const alreadyDone = session?.kycStatus === 'Verified';
  const [setup, setSetup] = useState<{ setupKey: string; qr: string } | null>(null);
  const [code, setCode] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const started = useRef(false);
  // False until we know this user belongs here, so a user who is sent on never sees this page flash.
  const [ready, setReady] = useState(false);

  // Every call makes a new secret, and two calls at the same moment make the API fail with 500 (one of them
  // loses a concurrent update). So the setup is started once, even when React runs effects twice in development.
  const start = useCallback(() => {
    setError(null);
    beginTwoFactorSetup()
      .then(async (s) => {
        // An SVG needs no canvas, so it renders the same in every browser and in tests.
        const svg = await QRCode.toString(s.otpAuthUri, { type: 'svg', margin: 1 });
        setSetup({ setupKey: s.setupKey, qr: `data:image/svg+xml;charset=utf-8,${encodeURIComponent(svg)}` });
      })
      .catch((e: unknown) => {
        if (e instanceof ApiError && e.code === 'TWO_FACTOR_ALREADY_ENABLED') {
          // 2FA on means onboarding finished earlier (ADR-S004).
          markVerified();
          navigate('/', { replace: true });
          return;
        }
        setError(e instanceof ApiError ? e.message : 'Cannot reach the server. Is the API running?');
      });
  }, [navigate, markVerified]);

  useEffect(() => {
    if (started.current || alreadyDone) {
      return;
    }
    started.current = true;
    // Onboarding order: a Pending user uploads the required documents first (the step can't be skipped by opening
    // this address directly), and someone who already has 2FA goes straight to the bank.
    nextOnboardingStep().then((step) => {
      if (step === 'documents') {
        navigate('/onboarding/documents', { replace: true });
      } else if (step === 'done') {
        markVerified();
        navigate('/', { replace: true });
      } else {
        setReady(true);
        start();
      }
    });
  }, [start, navigate, markVerified, alreadyDone]);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setError(null);
    setBusy(true);
    try {
      await confirmTwoFactorSetup(code);
      markVerified();
      navigate('/', { replace: true });
    } catch (e) {
      // The server checks the documents before the code (ADR-S004), so the code is still unused: upload, then retry.
      if (e instanceof ApiError && e.code === 'KYC_DOCUMENTS_MISSING') {
        navigate('/onboarding/documents', { replace: true });
        return;
      }
      setError(
        e instanceof ApiError && e.code === 'INVALID_TWO_FACTOR_CODE'
          ? 'That code is not valid. Enter the current code from your authenticator app.'
          : e instanceof ApiError
            ? e.message
            : 'Cannot reach the server. Is the API running?',
      );
    } finally {
      setBusy(false);
    }
  }

  if (alreadyDone) {
    return <Navigate to="/" replace />;
  }
  if (!ready) {
    return <p className="muted">Loading…</p>;
  }

  return (
    <div className="setup">
      <p className="muted">Step 3 of 3</p>
      <h1>Set up two-factor authentication</h1>
      <section className="card">
        <ol className="steps">
          <li>Install an authenticator app on your phone, e.g. Google Authenticator or Microsoft Authenticator.</li>
          <li>In the app, add an account and scan this QR code, or enter the setup key.</li>
          <li>Enter the 6-digit code the app shows.</li>
        </ol>
        {!setup && !error && <p className="muted">Preparing your QR code…</p>}
        {!setup && error && (
          <button type="button" className="secondary" onClick={start}>
            Try again
          </button>
        )}
        {setup && (
          <div className="qr">
            <img src={setup.qr} alt="QR code for your authenticator app" width={200} height={200} />
            <p>
              Setup key: <span className="mono setup-key">{setup.setupKey}</span>
            </p>
          </div>
        )}
        <form onSubmit={submit} aria-label="Verify code">
          <label>
            Code from the app
            <input
              inputMode="numeric"
              autoComplete="one-time-code"
              pattern="[0-9]{6}"
              maxLength={6}
              required
              value={code}
              onChange={(e) => setCode(e.target.value.replace(/\D/g, ''))}
            />
          </label>
          {error && (
            <p className="error" role="alert">
              {error}
            </p>
          )}
          <button type="submit" disabled={busy || !setup}>
            {busy ? 'Verifying…' : 'Verify & finish onboarding'}
          </button>
        </form>
      </section>
    </div>
  );
}
