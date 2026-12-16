import { useId, useState, type FormEvent } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { ApiError } from '../../api/client';
import { createVault } from '../../api/vaults';
import { TextField } from '../../components/TextField';
import { invalidEmail, MaxMembers, MinActiveMembers, MinThreshold, parseEmail, vaultError } from './vaultFormat';

type Fields = Record<string, string[]>;

const thresholds = Array.from({ length: MaxMembers - MinThreshold + 1 }, (_, i) => MinThreshold + i);

// SCR-15. The vault has no account until it is finalized, so the spec's initial deposit is a transfer to its IBAN
// once it is Active (ADR-V008).
export function CreateVaultPage() {
  const navigate = useNavigate();
  const thresholdId = useId();
  const membersId = useId();
  const [name, setName] = useState('');
  const [threshold, setThreshold] = useState(MinThreshold);
  const [members, setMembers] = useState('');
  const [fields, setFields] = useState<Fields>({});
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setError(null);
    const lines = members.split(/[\s,;]+/).filter(Boolean);
    const emails = lines.map(parseEmail);
    if (emails.some((email) => email === null)) {
      setFields({ memberEmails: [invalidEmail] });
      return;
    }
    setFields({});
    setBusy(true);
    try {
      const vault = await createVault({ name: name.trim(), currency: 'EUR', memberEmails: emails as string[], threshold });
      navigate(`/vaults/${vault.id}`);
    } catch (e) {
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

  // The API names unknown e-mails under memberEmails and rules like "don't list yourself" under members.
  const memberErrors = fields.memberEmails ?? fields.members;
  return (
    <div className="vaults">
      <h1>Create a shared vault</h1>
      <p className="page-intro">Name the vault, invite the members and choose how many of them must approve a withdrawal.</p>
      <form className="card" aria-label="Create a vault" onSubmit={submit} noValidate>
        <TextField label="Vault name" value={name} onChange={setName} maxLength={100} required errors={fields.name} />
        <p>
          Currency: <strong>EUR</strong>
        </p>
        {fields.currency && <p className="field-error">{fields.currency.join(' ')}</p>}
        <div className="field">
          <label htmlFor={thresholdId}>Approvals needed to pay out</label>
          <select id={thresholdId} value={threshold} onChange={(e) => setThreshold(Number(e.target.value))} aria-invalid={!!fields.threshold}>
            {thresholds.map((t) => (
              <option key={t} value={t}>
                {t} members
              </option>
            ))}
          </select>
          {fields.threshold && <span className="field-error">{fields.threshold.join(' ')}</span>}
        </div>
        <div className="field">
          <label htmlFor={membersId}>E-mails of the members to invite (optional)</label>
          <textarea
            id={membersId}
            rows={4}
            value={members}
            onChange={(e) => setMembers(e.target.value)}
            aria-invalid={!!memberErrors}
            aria-describedby={`${membersId}-note`}
          />
          {memberErrors ? (
            <span id={`${membersId}-note`} className="field-error">
              {memberErrors.join(' ')}
            </span>
          ) : (
            <span id={`${membersId}-note`} className="hint muted">
              One per line, e.g. laura.m@euroglobe.lt. They must be EuroGlobe customers who finished sign-up. You can invite more until you finalize.
            </span>
          )}
        </div>
        {error && (
          <p className="error" role="alert">
            {error}
          </p>
        )}
        <p className="muted">
          You become the vault's admin. It can be finalized once at least {MinActiveMembers} members, you included, have accepted; then
          it gets its own IBAN, and you can transfer money into it.
        </p>
        <div className="controls">
          <button type="submit" disabled={busy}>
            {busy ? 'Creating…' : 'Create vault'}
          </button>
          <Link to="/vaults">Cancel</Link>
        </div>
      </form>
    </div>
  );
}
