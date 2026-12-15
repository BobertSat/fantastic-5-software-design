import { useState, type FormEvent } from 'react';
import { Link, Navigate, useLocation } from 'react-router-dom';
import { ApiError } from '../api/client';
import { login } from '../api/endpoints';
import { useAuth } from '../auth/AuthContext';
import { Logo } from '../components/Logo';

// Login (spec §9.2). Once 2FA is on, the API answers TWO_FACTOR_REQUIRED and we ask for the 6-digit code.
export function LoginPage() {
  const { session, signIn } = useAuth();
  const location = useLocation();
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [totpCode, setTotpCode] = useState('');
  const [needsCode, setNeedsCode] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  // Where to go once signed in; set before signIn so this page's own redirect below uses it.
  const [target, setTarget] = useState<string | null>(null);

  const from = (location.state as { from?: string } | null)?.from ?? '/';
  if (session) {
    return <Navigate to={target ?? from} replace />;
  }

  async function submit(event: FormEvent) {
    event.preventDefault();
    setError(null);
    setBusy(true);
    try {
      const result = await login({ email, password, totpCode: needsCode ? totpCode : undefined });
      // Pending = registered but onboarding not finished: the documents and the 2FA setup (SCR-02) come next.
      setTarget(result.kycStatus === 'Pending' ? '/onboarding/documents' : from);
      signIn(result);
    } catch (e) {
      setError(messageFor(e, needsCode));
      if (e instanceof ApiError && e.code === 'TWO_FACTOR_REQUIRED') {
        setNeedsCode(true);
      }
    } finally {
      setBusy(false);
    }
  }

  return (
    <main className="auth-page">
      <form className="card auth-card" onSubmit={submit} aria-label="Sign in">
        <h1 className="auth-logo">
          <Logo size="large" />
        </h1>
        <label>
          Email
          <input type="email" autoComplete="username" required value={email} onChange={(e) => setEmail(e.target.value)} />
        </label>
        <label>
          Password
          <input type="password" autoComplete="current-password" required value={password} onChange={(e) => setPassword(e.target.value)} />
        </label>
        {needsCode && (
          <label>
            Authenticator code
            <input
              inputMode="numeric"
              autoComplete="one-time-code"
              pattern="[0-9]{6}"
              maxLength={6}
              required
              autoFocus
              value={totpCode}
              onChange={(e) => setTotpCode(e.target.value.replace(/\D/g, ''))}
            />
          </label>
        )}
        {error && (
          <p className="error" role="alert">
            {error}
          </p>
        )}
        <button type="submit" disabled={busy}>
          {busy ? 'Signing in…' : 'Sign in'}
        </button>
        <p className="muted switch">
          New to EuroGlobe? <Link to="/register">Create an account</Link>
        </p>
      </form>
    </main>
  );
}

function messageFor(error: unknown, askedForCode: boolean): string {
  if (error instanceof ApiError) {
    switch (error.code) {
      case 'INVALID_CREDENTIALS':
        return 'Wrong email or password.';
      case 'TWO_FACTOR_REQUIRED':
        return askedForCode ? 'Enter the 6-digit code from your authenticator app.' : 'Two-factor authentication is on: enter the code from your authenticator app.';
      case 'INVALID_TWO_FACTOR_CODE':
        return 'That code is not valid. Check your authenticator app and try again.';
      default:
        return error.message;
    }
  }
  return 'Cannot reach the server. Is the API running?';
}
