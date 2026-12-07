import { render } from '@testing-library/react';
import { StrictMode } from 'react';
import { MemoryRouter } from 'react-router-dom';
import { App } from '../App';
import { AuthProvider } from '../auth/AuthContext';
import type { LoginResult } from '../api/types';

export function signedInAs(result: LoginResult) {
  sessionStorage.setItem('euroglobe.session', JSON.stringify({ token: result.token, expiresAt: result.expiresAt, kycStatus: result.kycStatus }));
}

/** strict: render like main.tsx does in development, where React runs effects twice. */
export function renderApp(path = '/', { strict = false } = {}) {
  const tree = (
    <MemoryRouter initialEntries={[path]}>
      <AuthProvider>
        <App />
      </AuthProvider>
    </MemoryRouter>
  );
  return render(strict ? <StrictMode>{tree}</StrictMode> : tree);
}
