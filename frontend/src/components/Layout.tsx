import { useEffect, useState, type ReactNode } from 'react';
import { getProfile } from '../api/endpoints';
import type { UserProfile } from '../api/types';
import { useAuth } from '../auth/AuthContext';

export function Layout({ children }: { children: ReactNode }) {
  const { signOut } = useAuth();
  const [profile, setProfile] = useState<UserProfile | null>(null);

  useEffect(() => {
    let active = true;
    getProfile()
      .then((p) => {
        if (active) {
          setProfile(p);
        }
      })
      // The name in the header is a nicety; the page itself shows any real error.
      .catch(() => {});
    return () => {
      active = false;
    };
  }, []);

  return (
    <>
      <header className="topbar">
        <span className="brand">EuroGlobe Bank</span>
        <span className="spacer" />
        {profile && <span className="user">{profile.fullName}</span>}
        <button type="button" className="link" onClick={signOut}>
          Sign out
        </button>
      </header>
      <main className="content">{children}</main>
    </>
  );
}
