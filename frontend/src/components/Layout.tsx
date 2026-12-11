import { useEffect, useState, type ReactNode } from 'react';
import { NavLink } from 'react-router-dom';
import { getProfile } from '../api/endpoints';
import type { UserProfile } from '../api/types';
import { useAuth } from '../auth/AuthContext';

export function Layout({ children }: { children: ReactNode }) {
  const { session, signOut } = useAuth();
  // During onboarding (documents, then 2FA) the bank's pages aren't open yet, so their links are hidden.
  const onboarding = session?.kycStatus === 'Pending';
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
        <nav aria-label="Main" hidden={onboarding}>
          <NavLink to="/" end>
            Overview
          </NavLink>
          <NavLink to="/accounts">Accounts</NavLink>
          <NavLink to="/cards">Cards</NavLink>
          <NavLink to="/card-payment">Card payment</NavLink>
          <NavLink to="/investments">Investments</NavLink>
          <NavLink to="/mortgages">Mortgages</NavLink>
          <NavLink to="/leasing">Leasing</NavLink>
          <NavLink to="/vaults">Vaults</NavLink>
        </nav>
        <span className="spacer" />
        {profile && <span>{profile.fullName}</span>}
        <button type="button" className="link" onClick={signOut}>
          Sign out
        </button>
      </header>
      <main className="content">{children}</main>
    </>
  );
}
