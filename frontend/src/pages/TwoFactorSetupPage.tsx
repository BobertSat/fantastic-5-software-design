import QRCode from 'qrcode';
import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react';
import { useNavigate } from 'react-router-dom';
import { ApiError } from '../api/client';
import { beginTwoFactorSetup, confirmTwoFactorSetup } from '../api/endpoints';

// SCR-02: scan the QR code (or type the key) into an authenticator app, then enter the first code.
// Confirming turns 2FA on and makes a Pending user Verified, which also opens their EUR account (ADR-S004).
export function TwoFactorSetupPage() {
  const navigate = useNavigate();
  const [setup, setSetup] = useState<{ setupKey: string; qr: string } | null>(null);
  const [code, setCode] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const started = useRef(false);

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
          navigate('/', { replace: true });
          return;
        }
        setError(e instanceof ApiError ? e.message : 'Cannot reach the server. Is the API running?');
      });
  }, [navigate]);

  useEffect(() => {
    if (started.current) {
      return;
    }
    started.current = true;
    start();
  }, [start]);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setError(null);
    setBusy(true);
    try {
      await confirmTwoFactorSetup(code);
      navigate('/', { replace: true });
    } catch (e) {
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

  return (
    <div className="setup">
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
