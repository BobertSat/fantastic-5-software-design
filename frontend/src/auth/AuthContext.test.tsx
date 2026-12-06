import { render } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { readSession, useAuth } from './AuthContext';

const key = 'euroglobe.session';

describe('readSession', () => {
  it('returns a session that has not expired', () => {
    sessionStorage.setItem(key, JSON.stringify({ token: 't', expiresAt: '2030-01-01T00:00:00Z' }));
    expect(readSession(new Date('2029-12-31T00:00:00Z'))?.token).toBe('t');
  });

  it('drops an expired session', () => {
    sessionStorage.setItem(key, JSON.stringify({ token: 't', expiresAt: '2026-01-01T00:00:00Z' }));
    expect(readSession(new Date('2026-06-01T00:00:00Z'))).toBeNull();
    expect(sessionStorage.getItem(key)).toBeNull();
  });

  it('drops a corrupted session', () => {
    sessionStorage.setItem(key, '{not json');
    expect(readSession()).toBeNull();
    expect(sessionStorage.getItem(key)).toBeNull();
  });
});

describe('useAuth', () => {
  it('must be used inside the provider', () => {
    function Orphan() {
      useAuth();
      return null;
    }
    expect(() => render(<Orphan />)).toThrow('useAuth must be used inside <AuthProvider>.');
  });
});
