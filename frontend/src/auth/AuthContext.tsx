import { createContext, useCallback, useContext, useMemo, useState, type ReactNode } from 'react';
import { configureClient } from '../api/client';
import type { LoginResult } from '../api/types';

// The login token lives in sessionStorage: it survives a page refresh but is gone when the tab closes,
// and it is never put in a URL. The API decides when it expires (ADR-S002); we also drop it at that time.
const StorageKey = 'euroglobe.session';

interface Session {
  token: string;
  expiresAt: string;
}

interface AuthState {
  session: Session | null;
  signIn: (result: LoginResult) => void;
  signOut: () => void;
}

const AuthContext = createContext<AuthState | null>(null);

export function readSession(now: Date = new Date()): Session | null {
  const raw = sessionStorage.getItem(StorageKey);
  if (!raw) {
    return null;
  }
  try {
    const session = JSON.parse(raw) as Session;
    if (!session.token || new Date(session.expiresAt) <= now) {
      sessionStorage.removeItem(StorageKey);
      return null;
    }
    return session;
  } catch {
    sessionStorage.removeItem(StorageKey);
    return null;
  }
}

export function AuthProvider({ children }: { children: ReactNode }) {
  const [session, setSession] = useState<Session | null>(() => readSession());

  const signOut = useCallback(() => {
    sessionStorage.removeItem(StorageKey);
    setSession(null);
  }, []);

  const signIn = useCallback((result: LoginResult) => {
    const next: Session = { token: result.token, expiresAt: result.expiresAt };
    sessionStorage.setItem(StorageKey, JSON.stringify(next));
    setSession(next);
  }, []);

  // Every API call sends the current token, even one that has just expired: the API answers 401 and that signs
  // the user out, back to the login page.
  configureClient(() => session?.token ?? null, signOut);

  const value = useMemo(() => ({ session, signIn, signOut }), [session, signIn, signOut]);
  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth(): AuthState {
  const state = useContext(AuthContext);
  if (!state) {
    throw new Error('useAuth must be used inside <AuthProvider>.');
  }
  return state;
}
