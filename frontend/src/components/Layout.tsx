import { useEffect, useState, type ReactNode } from 'react';
import { NavLink, useLocation } from 'react-router-dom';
import { getProfile } from '../api/endpoints';
import type { UserProfile } from '../api/types';
import { useAuth } from '../auth/AuthContext';
import { Collapse } from './Collapse';
import { Icon, type IconName } from './Icon';
import { Logo } from './Logo';

// The bank's sections, grouped as a private bank would: everyday banking, saving and investing, borrowing.
type NavItem = { to: string; label: string; end?: boolean };
const groups: { title: string; icon: IconName; links: NavItem[] }[] = [
  {
    title: 'Banking',
    icon: 'bank',
    links: [
      { to: '/', label: 'Overview', end: true },
      { to: '/accounts', label: 'Accounts' },
      { to: '/cards', label: 'Cards' },
      { to: '/card-payment', label: 'Card payment' },
    ],
  },
  {
    title: 'Wealth',
    icon: 'wealth',
    links: [
      { to: '/investments', label: 'Investments' },
      { to: '/vaults', label: 'Vaults' },
    ],
  },
  {
    title: 'Borrowing',
    icon: 'borrowing',
    links: [
      { to: '/mortgages', label: 'Mortgages' },
      { to: '/leasing', label: 'Leasing' },
    ],
  },
];

/** The link is the page that's open (Overview only on "/" itself, the others also for the pages under them). */
function isCurrent(link: NavItem, pathname: string) {
  return link.end ? pathname === link.to : pathname === link.to || pathname.startsWith(`${link.to}/`);
}

/** "Jonas Kazlauskas" -> "JK", for the monogram next to the name. */
function initials(fullName: string) {
  const parts = fullName.trim().split(/\s+/);
  return ((parts[0]?.[0] ?? '') + (parts.length > 1 ? parts[parts.length - 1][0] : '')).toUpperCase();
}

// A navy sidebar with the logo, the sections and the signed-in user; on a phone it is a drawer behind a menu button.
export function Layout({ children }: { children: ReactNode }) {
  const { session, signOut } = useAuth();
  // During onboarding (documents, then 2FA) the bank's pages aren't open yet, so their links are hidden.
  const onboarding = session?.kycStatus === 'Pending';
  const [profile, setProfile] = useState<UserProfile | null>(null);
  const [menuOpen, setMenuOpen] = useState(false);
  const location = useLocation();
  // Each group slides open and shut under its title; the group of the page that's open is opened for you.
  const currentGroup = groups.find((g) => g.links.some((l) => isCurrent(l, location.pathname)))?.title;
  const [openGroups, setOpenGroups] = useState<string[]>(currentGroup ? [currentGroup] : []);
  const [shownPath, setShownPath] = useState(location.pathname);
  if (location.pathname !== shownPath) {
    setShownPath(location.pathname);
    if (currentGroup && !openGroups.includes(currentGroup)) {
      setOpenGroups([...openGroups, currentGroup]);
    }
  }
  const toggleGroup = (title: string) => setOpenGroups((open) => (open.includes(title) ? open.filter((t) => t !== title) : [...open, title]));

  useEffect(() => {
    let active = true;
    getProfile()
      .then((p) => {
        if (active) {
          setProfile(p);
        }
      })
      // The name in the sidebar is a nicety; the page itself shows any real error.
      .catch(() => {});
    return () => {
      active = false;
    };
  }, []);

  // A link was followed: close the phone menu.
  useEffect(() => setMenuOpen(false), [location.pathname]);

  return (
    <div className={menuOpen ? 'app menu-open' : 'app'}>
      <header className="mobile-bar">
        <button type="button" className="icon-button" aria-label={menuOpen ? 'Close menu' : 'Open menu'} aria-expanded={menuOpen} onClick={() => setMenuOpen((o) => !o)}>
          <Icon name={menuOpen ? 'close' : 'menu'} />
        </button>
        <Logo size="small" onDark />
      </header>

      <aside className="sidebar">
        <div className="sidebar-logo">
          <Logo size="medium" onDark />
        </div>
        <nav aria-label="Main" hidden={onboarding}>
          {groups.map((g) => {
            const open = openGroups.includes(g.title);
            return (
              <div key={g.title} className="nav-group">
                <button type="button" className="nav-title" aria-expanded={open} onClick={() => toggleGroup(g.title)}>
                  <Icon name={g.icon} />
                  <span>{g.title}</span>
                  <svg className="nav-arrow" viewBox="0 0 10 10" aria-hidden="true" focusable="false">
                    <path d="M3 1.5 7.5 5 3 8.5z" fill="currentColor" />
                  </svg>
                </button>
                <Collapse open={open}>
                  {g.links.map((l) => (
                    <NavLink key={l.to} to={l.to} end={l.end}>
                      {l.label}
                    </NavLink>
                  ))}
                </Collapse>
              </div>
            );
          })}
        </nav>
        <div className="sidebar-user">
          {profile && (
            <span className="avatar" aria-hidden="true">
              {initials(profile.fullName)}
            </span>
          )}
          <span className="sidebar-who">
            {profile && <span className="sidebar-name">{profile.fullName}</span>}
            <button type="button" className="link" onClick={signOut}>
              Sign out
            </button>
          </span>
        </div>
      </aside>
      {menuOpen && <div className="backdrop" onClick={() => setMenuOpen(false)} aria-hidden="true" />}

      <main className="content">{children}</main>
    </div>
  );
}
