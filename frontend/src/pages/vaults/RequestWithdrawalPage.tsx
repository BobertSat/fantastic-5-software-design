import { useState, type FormEvent } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { ApiError } from '../../api/client';
import { useLoad } from '../../api/useLoad';
import { getVault, requestWithdrawal, type Vault } from '../../api/vaults';
import { Section } from '../../components/Section';
import { TextField } from '../../components/TextField';
import { invalidAmount, money, parseAmount } from '../../format';
import { vaultError } from './vaultFormat';

type Fields = Record<string, string[]>;

const maxReason = 140;

// SCR-18. Sending the request is the requester's own approval and reserves the money at once (ADR-V003, ADR-V005).
export function RequestWithdrawalPage() {
  const { id = '' } = useParams();
  const vault = useLoad(() => getVault(id));

  return (
    <div className="vaults">
      <Link className="back-link" to={`/vaults/${id}`}>
        Back to the vault
      </Link>
      <h1>Request a withdrawal</h1>
      <Section error={vault.error} loaded={vault.data}>
        {(v) =>
          v.status === 'Active' ? (
            <WithdrawalForm vault={v} />
          ) : (
            <p className="warning">Money can be withdrawn once the vault is finalized.</p>
          )
        }
      </Section>
    </div>
  );
}

function WithdrawalForm({ vault }: { vault: Vault }) {
  const navigate = useNavigate();
  const [amount, setAmount] = useState('');
  const [toIban, setToIban] = useState('');
  const [reason, setReason] = useState('');
  const [code, setCode] = useState('');
  const [fields, setFields] = useState<Fields>({});
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const available = vault.availableBalance;

  async function submit(event: FormEvent) {
    event.preventDefault();
    setError(null);
    const value = parseAmount(amount);
    if (value === null) {
      setFields({ amount: [invalidAmount] });
      return;
    }
    if (available !== null && value > available) {
      setFields({ amount: [`That is more than the available ${money(available, vault.currency)}.`] });
      return;
    }
    setFields({});
    setBusy(true);
    try {
      await requestWithdrawal(vault.id, { amount: value, toIban: toIban.replace(/\s+/g, '').toUpperCase(), reason: reason.trim(), totpCode: code });
      navigate(`/vaults/${vault.id}`);
    } catch (e) {
      setCode('');
      if (e instanceof ApiError && e.status === 400 && Object.keys(e.fields).length > 0) {
        setFields(e.fields);
        setError('Please correct the marked fields.');
      } else {
        setError(vaultError(e));
      }
    } finally {
      setBusy(false);
    }
  }

  const others = vault.threshold - 1;
  return (
    <form className="card" aria-label="Request a withdrawal" onSubmit={submit} noValidate>
      <h2>{vault.name}</h2>
      <TextField
        label="Amount (EUR)"
        value={amount}
        onChange={setAmount}
        inputMode="decimal"
        errors={fields.amount}
        hint={available === null ? undefined : `Available: ${money(available, vault.currency)}`}
      />
      <TextField label="To IBAN" value={toIban} onChange={setToIban} autoComplete="off" errors={fields.toIban} />
      <TextField
        label="Reason"
        value={reason}
        onChange={setReason}
        maxLength={maxReason}
        errors={fields.reason}
        hint="The other members see it when they decide."
      />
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
      <p className="muted">
        The amount is reserved as soon as you send the request, and your request counts as your approval.{' '}
        {others === 1 ? '1 more member has' : `${others} more members have`} to approve it within 24 hours, or the money is released.
      </p>
      <div className="controls">
        <button type="submit" disabled={busy || code.length !== 6}>
          {busy ? 'Sending…' : 'Sign and send the request'}
        </button>
        <Link to={`/vaults/${vault.id}`}>Cancel</Link>
      </div>
    </form>
  );
}
