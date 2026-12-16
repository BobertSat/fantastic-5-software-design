import { useState, type FormEvent } from 'react';
import { Link } from 'react-router-dom';
import { errorMessage } from '../api/client';
import { getAccounts, openAccount } from '../api/endpoints';
import type { AccountView } from '../api/types';
import { useLoad } from '../api/useLoad';
import { Section } from '../components/Section';
import { iban, money } from '../format';

// The currencies an account can be opened in (ADR-A003).
const currencies = ['EUR', 'USD', 'GBP'];

// Multi-currency accounts: my accounts, and opening one in another currency.
export function AccountsPage() {
  const accounts = useLoad(getAccounts);

  return (
    <div className="accounts">
      <h1>Accounts</h1>
      <p className="page-intro">Your accounts in euro and other currencies, with their IBANs and balances.</p>
      <section className="card" aria-labelledby="my-accounts-title">
        <h2 id="my-accounts-title">My accounts</h2>
        <Section error={accounts.error} loaded={accounts.data}>
          {(a) => <AccountList accounts={a} />}
        </Section>
      </section>
      <section className="card" aria-labelledby="open-title">
        <h2 id="open-title">Open an account</h2>
        <OpenAccountForm onOpened={accounts.reload} />
      </section>
    </div>
  );
}

function AccountList({ accounts }: { accounts: AccountView[] }) {
  if (accounts.length === 0) {
    return <p className="muted">You have no accounts yet.</p>;
  }
  return (
    <table>
      <thead>
        <tr>
          <th>Account</th>
          <th>Currency</th>
          <th className="num">Balance</th>
          <th className="num">Available</th>
        </tr>
      </thead>
      <tbody>
        {accounts.map((a) => (
          <tr key={a.id}>
            <td className="mono">
              <Link to={`/accounts/${a.id}`}>{iban(a.iban)}</Link>
              {a.status !== 'Active' && <span className="badge">{a.status}</span>}
            </td>
            <td>{a.currency}</td>
            <td className="num">{money(a.balance, a.currency)}</td>
            <td className="num">{money(a.availableBalance, a.currency)}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

function OpenAccountForm({ onOpened }: { onOpened: () => void }) {
  const [currency, setCurrency] = useState(currencies[0]);
  const [error, setError] = useState<string | null>(null);
  const [opened, setOpened] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setError(null);
    setOpened(null);
    setBusy(true);
    try {
      const account = await openAccount(currency);
      setOpened(`Your ${account.currency} account ${iban(account.iban)} is open.`);
      onOpened();
    } catch (e) {
      setError(errorMessage(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <form onSubmit={submit} aria-label="Open an account">
      <label>
        Currency
        <select value={currency} onChange={(e) => setCurrency(e.target.value)}>
          {currencies.map((c) => (
            <option key={c} value={c}>
              {c}
            </option>
          ))}
        </select>
      </label>
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
      {opened && (
        <p className="success" role="status">
          {opened}
        </p>
      )}
      <button type="submit" disabled={busy}>
        {busy ? 'Opening…' : 'Open account'}
      </button>
    </form>
  );
}
