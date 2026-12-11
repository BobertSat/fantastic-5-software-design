import { Navigate, Route, Routes } from 'react-router-dom';
import { RequireAuth } from './auth/RequireAuth';
import { Layout } from './components/Layout';
import { AccountPage } from './pages/AccountPage';
import { AccountsPage } from './pages/AccountsPage';
import { CardPaymentPage } from './pages/CardPaymentPage';
import { CardsPage } from './pages/CardsPage';
import { DashboardPage } from './pages/DashboardPage';
import { InvestmentsPage } from './pages/InvestmentsPage';
import { CatalogPage } from './pages/leasing/CatalogPage';
import { ConfigureLeasePage } from './pages/leasing/ConfigureLeasePage';
import { LeasePage } from './pages/leasing/LeasePage';
import { LeasesPage } from './pages/leasing/LeasesPage';
import { CreateVaultPage } from './pages/vaults/CreateVaultPage';
import { RequestWithdrawalPage } from './pages/vaults/RequestWithdrawalPage';
import { VaultPage } from './pages/vaults/VaultPage';
import { VaultsPage } from './pages/vaults/VaultsPage';
import { WithdrawalPage } from './pages/vaults/WithdrawalPage';
import { LoginPage } from './pages/LoginPage';
import { ApplyMortgagePage } from './pages/mortgages/ApplyMortgagePage';
import { MortgagePage } from './pages/mortgages/MortgagePage';
import { MortgagesPage } from './pages/mortgages/MortgagesPage';
import { RegisterPage } from './pages/RegisterPage';
import { RoundUpsPage } from './pages/RoundUpsPage';
import { TransferPage } from './pages/TransferPage';
import { TwoFactorSetupPage } from './pages/TwoFactorSetupPage';
// Onboarding step between registration and 2FA (SCR-01A/B/C document uploads).
import { OnboardingDocumentsPage } from './pages/OnboardingDocumentsPage';

export function App() {
  return (
    <Routes>
      <Route path="/login" element={<LoginPage />} />
      <Route path="/register" element={<RegisterPage />} />
      <Route
        path="/setup-2fa"
        element={
          <RequireAuth>
            <Layout>
              <TwoFactorSetupPage />
            </Layout>
          </RequireAuth>
        }
      />
      <Route
        path="/onboarding/documents"
        element={
          <RequireAuth>
            <Layout>
              <OnboardingDocumentsPage />
            </Layout>
          </RequireAuth>
        }
      />
      <Route
        path="/"
        element={
          <RequireAuth>
            <Layout>
              <DashboardPage />
            </Layout>
          </RequireAuth>
        }
      />
      <Route
        path="/accounts"
        element={
          <RequireAuth>
            <Layout>
              <AccountsPage />
            </Layout>
          </RequireAuth>
        }
      />
      <Route
        path="/accounts/:id"
        element={
          <RequireAuth>
            <Layout>
              <AccountPage />
            </Layout>
          </RequireAuth>
        }
      />
      <Route
        path="/transfers/new"
        element={
          <RequireAuth>
            <Layout>
              <TransferPage />
            </Layout>
          </RequireAuth>
        }
      />
      <Route
        path="/card-payment"
        element={
          <RequireAuth>
            <Layout>
              <CardPaymentPage />
            </Layout>
          </RequireAuth>
        }
      />
      <Route
        path="/cards"
        element={
          <RequireAuth>
            <Layout>
              <CardsPage />
            </Layout>
          </RequireAuth>
        }
      />
      <Route
        path="/investments"
        element={
          <RequireAuth>
            <Layout>
              <InvestmentsPage />
            </Layout>
          </RequireAuth>
        }
      />
      <Route
        path="/investments/round-ups"
        element={
          <RequireAuth>
            <Layout>
              <RoundUpsPage />
            </Layout>
          </RequireAuth>
        }
      />
      <Route
        path="/mortgages"
        element={
          <RequireAuth>
            <Layout>
              <MortgagesPage />
            </Layout>
          </RequireAuth>
        }
      />
      <Route
        path="/mortgages/apply"
        element={
          <RequireAuth>
            <Layout>
              <ApplyMortgagePage />
            </Layout>
          </RequireAuth>
        }
      />
      <Route
        path="/mortgages/:id"
        element={
          <RequireAuth>
            <Layout>
              <MortgagePage />
            </Layout>
          </RequireAuth>
        }
      />
      <Route
        path="/leasing"
        element={
          <RequireAuth>
            <Layout>
              <LeasesPage />
            </Layout>
          </RequireAuth>
        }
      />
      <Route
        path="/leasing/catalog"
        element={
          <RequireAuth>
            <Layout>
              <CatalogPage />
            </Layout>
          </RequireAuth>
        }
      />
      <Route
        path="/leasing/new"
        element={
          <RequireAuth>
            <Layout>
              <ConfigureLeasePage />
            </Layout>
          </RequireAuth>
        }
      />
      <Route
        path="/leasing/:id"
        element={
          <RequireAuth>
            <Layout>
              <LeasePage />
            </Layout>
          </RequireAuth>
        }
      />
      <Route
        path="/vaults"
        element={
          <RequireAuth>
            <Layout>
              <VaultsPage />
            </Layout>
          </RequireAuth>
        }
      />
      <Route
        path="/vaults/new"
        element={
          <RequireAuth>
            <Layout>
              <CreateVaultPage />
            </Layout>
          </RequireAuth>
        }
      />
      <Route
        path="/vaults/:id"
        element={
          <RequireAuth>
            <Layout>
              <VaultPage />
            </Layout>
          </RequireAuth>
        }
      />
      <Route
        path="/vaults/:id/withdraw"
        element={
          <RequireAuth>
            <Layout>
              <RequestWithdrawalPage />
            </Layout>
          </RequireAuth>
        }
      />
      <Route
        path="/vaults/:id/withdrawals/:wid"
        element={
          <RequireAuth>
            <Layout>
              <WithdrawalPage />
            </Layout>
          </RequireAuth>
        }
      />
      <Route path="*" element={<Navigate to="/" replace />} />
    </Routes>
  );
}
