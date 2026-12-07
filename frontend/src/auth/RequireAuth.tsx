import type { ReactNode } from 'react';
import { Navigate, useLocation } from 'react-router-dom';
import { useAuth } from './AuthContext';

// The onboarding steps a Pending user may open (SCR-01 documents, then SCR-02 2FA).
const onboardingPaths = ['/onboarding/documents', '/setup-2fa'];

export function RequireAuth({ children }: { children: ReactNode }) {
  const { session } = useAuth();
  const location = useLocation();
  if (!session) {
    return <Navigate to="/login" replace state={{ from: location.pathname }} />;
  }
  // Until onboarding is finished the bank itself is closed (the account only opens after 2FA), so every other page
  // leads back to it. The API still refuses unverified users on its own; this keeps the screens in the spec's order.
  if (session.kycStatus === 'Pending' && !onboardingPaths.includes(location.pathname)) {
    return <Navigate to="/onboarding/documents" replace />;
  }
  return <>{children}</>;
}
