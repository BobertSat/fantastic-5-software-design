import { useState, type FormEvent } from 'react';
import { Link } from 'react-router-dom';
import { errorMessage } from '../api/client';
import { getAccounts, sendTransfer } from '../api/endpoints';
import type { AccountView } from '../api/types';
import { useLoad } from '../api/useLoad';
import { Section } from '../components/Section';
import { iban, invalidAmount, money, parseAmount } from '../format';

// The server refuses transfers from vault (group) accounts and accounts that are not active (ADR-A001, ADR-A005).
const canSendFrom = (a: AccountView) => a.type !== 'Group' && a.status === 'Active';

// Instant transfer, confirmed with a code from the authenticator app (2FA/SCA, ADR-A004).
export function TransferPage() {
  const accounts = useLoad(getAccounts);

  return (
    <div className="transfer">
      <h1>New transfer</h1>
      <p className="page-intro">Send money from one of your accounts to any IBAN.</p>
      <section className="card" aria-labelledby="transfer-title">
        <h2 id="transfer-title">Send money</h2>
        <Section error={accounts.error} loaded={accounts.data}>
          {(a) => <TransferForm accounts={a.filter(canSendFrom)} onSent={accounts.reload} />}
        </Section>
      </section>
    </div>
  );
}

function TransferForm({ accounts, onSent }: { accounts: AccountView[]; onSent: () => void }) {
  const [fromId, setFromId] = useState(accounts[0]?.id ?? '');
  const [toIban, setToIban] = useState('');
  const [amount, setAmount] = useState('');
  const [code, setCode] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [sent, setSent] = useState<{ text: string; accountId: string } | null>(null);
  const [busy, setBusy] = useState(false);

  if (accounts.length === 0) {
    return <p className="muted">You have no active account to send from.</p>;
  }
  const from = accounts.find((a) => a.id === fromId) ?? accounts[0];

  async function submit(event: FormEvent) {
    event.preventDefault();
    setError(null);
    setSent(null);
    const value = parseAmount(amount);
    // Checked here, so a typo doesn't use up the authenticator code.
    if (value === null) {
      setError(invalidAmount);
      return;
    }
    setBusy(true);
    const to = toIban.replace(/\s+/g, '').toUpperCase();
    try {
      const result = await sendTransfer(from.id, { toIban: to, amount: value, currency: from.currency, totpCode: code });
      setSent({ text: `Sent ${money(value, from.currency)} to ${iban(to)}. Transfer ${result.transferId} is ${result.status}.`, accountId: from.id });
      setToIban('');
      setAmount('');
      onSent();
    } catch (e) {
      setError(errorMessage(e));
    } finally {
      // A code works only once, so always ask for a fresh one.
      setCode('');
      setBusy(false);
    }
  }

  return (
    <form onSubmit={submit} aria-label="New transfer">
      <label>
        From
        <select value={from.id} onChange={(e) => setFromId(e.target.value)}>
          {accounts.map((a) => (
            <option key={a.id} value={a.id}>
              {iban(a.iban)} – {money(a.availableBalance, a.currency)}
            </option>
          ))}
        </select>
      </label>
      <label>
        Recipient IBAN
        <input required value={toIban} onChange={(e) => setToIban(e.target.value)} placeholder="LT12 3456 7890 1234 5678" />
      </label>
      <label>
        Amount in {from.currency}
        <input inputMode="decimal" required value={amount} onChange={(e) => setAmount(e.target.value)} />
      </label>
      <label>
        Code from your authenticator app
        <input
          inputMode="numeric"
          autoComplete="one-time-code"
          pattern="[0-9]{6}"
          maxLength={6}
          required
          value={code}
          onChange={(e) => setCode(e.target.value.replace(/\D/g, ''))}
        />
      </label>
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
      {sent && (
        <p className="success" role="status">
          {sent.text} <Link className="action-link" to={`/accounts/${sent.accountId}`}>View in the account</Link>
        </p>
      )}
      <button type="submit" disabled={busy}>
        {busy ? 'Sending…' : 'Send'}
      </button>
    </form>
  );
}
