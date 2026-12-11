import { useState, type FormEvent } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { getProfile } from '../../api/endpoints';
import { useLoad } from '../../api/useLoad';
import { acceptInvitation, declineInvitation, finalizeVault, getVault, inviteMember, type Vault } from '../../api/vaults';
import { Section } from '../../components/Section';
import { TextField } from '../../components/TextField';
import { dateTime, iban } from '../../format';
import {
  activeMembers,
  invalidUserId,
  isAdmin,
  MemberName,
  memberStatusLabels,
  MinActiveMembers,
  myStatus,
  parseUserId,
  vaultError,
  VaultBadge,
} from './vaultFormat';

// One vault, showing what its state allows (ADR-V001, ADR-V008): Forming -> SCR-16 members and invitations;
// Active -> SCR-17 the vault's account.
export function VaultPage() {
  const { id = '' } = useParams();
  const vault = useLoad(() => getVault(id));
  const profile = useLoad(getProfile);
  const me = profile.data?.id;

  return (
    <div className="vaults">
      <p>
        <Link to="/vaults">Back to my vaults</Link>
      </p>
      <Section error={vault.error} loaded={me ? vault.data : undefined}>
        {(v) => (
          <>
            <h1>
              {v.name} <VaultBadge status={v.status} />
            </h1>
            {v.status === 'Forming' ? <Forming vault={v} me={me} onChanged={vault.reload} /> : <ActiveVault vault={v} me={me} />}
          </>
        )}
      </Section>
    </div>
  );
}

function Members({ vault, me }: { vault: Vault; me?: string }) {
  return (
    <table aria-label="Members">
      <thead>
        <tr>
          <th>Member</th>
          <th>Role</th>
          <th>Status</th>
        </tr>
      </thead>
      <tbody>
        {vault.members.map((m) => (
          <tr key={m.userId}>
            <td>
              <MemberName userId={m.userId} me={me} />
            </td>
            <td>{m.role}</td>
            <td>{memberStatusLabels[m.status]}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

/** SCR-16: the members so far; the admin invites and finalizes, an invitee accepts or declines. */
function Forming({ vault, me, onChanged }: { vault: Vault; me?: string; onChanged: () => void }) {
  const admin = isAdmin(vault, me);
  const accepted = activeMembers(vault);
  return (
    <>
      <section className="card" aria-labelledby="members-title">
        <h2 id="members-title">Members</h2>
        <Members vault={vault} me={me} />
        <p>
          {accepted} of at least {MinActiveMembers} members have accepted. Paying out will need {vault.threshold} approvals.
        </p>
      </section>
      {myStatus(vault, me) === 'Invited' && <Answer vault={vault} onChanged={onChanged} />}
      {admin && <Invite vault={vault} onChanged={onChanged} />}
      {admin && <Finalize vault={vault} onChanged={onChanged} />}
    </>
  );
}

function Answer({ vault, onChanged }: { vault: Vault; onChanged: () => void }) {
  const navigate = useNavigate();
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  async function answer(accept: boolean) {
    setBusy(true);
    setError(null);
    try {
      if (accept) {
        await acceptInvitation(vault.id);
        onChanged();
      } else {
        // A member who declined can't see the vault any more (ADR-V002).
        await declineInvitation(vault.id);
        navigate('/vaults');
      }
    } catch (e) {
      setError(vaultError(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <section className="card" aria-labelledby="answer-title">
      <h2 id="answer-title">You are invited</h2>
      <p>If you accept, you can see the vault's money and approve or reject its payouts.</p>
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
      <div className="controls">
        <button type="button" disabled={busy} onClick={() => answer(true)}>
          Accept
        </button>
        <button type="button" className="secondary" disabled={busy} onClick={() => answer(false)}>
          Decline
        </button>
      </div>
    </section>
  );
}

function Invite({ vault, onChanged }: { vault: Vault; onChanged: () => void }) {
  const [userId, setUserId] = useState('');
  const [fieldError, setFieldError] = useState<string[] | undefined>();
  const [error, setError] = useState<string | null>(null);
  const [done, setDone] = useState(false);
  const [busy, setBusy] = useState(false);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setError(null);
    setDone(false);
    const id = parseUserId(userId);
    if (!id) {
      setFieldError([invalidUserId]);
      return;
    }
    setFieldError(undefined);
    setBusy(true);
    try {
      await inviteMember(vault.id, id);
      setUserId('');
      setDone(true);
      onChanged();
    } catch (e) {
      setError(vaultError(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <form className="card" aria-label="Invite a member" onSubmit={submit} noValidate>
      <h2>Invite a member</h2>
      <TextField
        label="Member id"
        value={userId}
        onChange={setUserId}
        errors={fieldError}
        hint="They find it on their Shared vaults page. Check it before inviting: an id nobody uses stays invited and is never answered."
        autoComplete="off"
      />
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
      {done && (
        <p className="success" role="status">
          Invited. They see the invitation on their Shared vaults page.
        </p>
      )}
      <button type="submit" disabled={busy}>
        Invite
      </button>
    </form>
  );
}

function Finalize({ vault, onChanged }: { vault: Vault; onChanged: () => void }) {
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const accepted = activeMembers(vault);
  const waitingFor =
    accepted < MinActiveMembers
      ? `At least ${MinActiveMembers} members must accept first; ${accepted} have.`
      : vault.threshold > accepted
        ? `${vault.threshold} approvals are needed, but only ${accepted} members have accepted.`
        : null;

  async function finalize() {
    setBusy(true);
    setError(null);
    try {
      await finalizeVault(vault.id);
      onChanged();
    } catch (e) {
      setError(vaultError(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <section className="card" aria-labelledby="finalize-title">
      <h2 id="finalize-title">Finalize</h2>
      <p>Finalizing opens the vault's account. Invitations nobody answered are closed, and no one can join afterwards.</p>
      {waitingFor && <p className="warning">{waitingFor}</p>}
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
      <button type="button" disabled={busy || waitingFor !== null} onClick={finalize}>
        Finalize the vault
      </button>
    </section>
  );
}

/** SCR-17: the vault's account and members. */
function ActiveVault({ vault, me }: { vault: Vault; me?: string }) {
  return (
    <section className="card" aria-labelledby="account-title">
      <h2 id="account-title">Vault account</h2>
      <dl className="facts">
        <dt>IBAN</dt>
        <dd>{vault.iban ? iban(vault.iban) : 'Not available right now'}</dd>
        <dt>Approvals needed</dt>
        <dd>
          {vault.threshold} of {activeMembers(vault)} members
        </dd>
        <dt>Created</dt>
        <dd>{dateTime(vault.createdAt)}</dd>
      </dl>
      <Members vault={{ ...vault, members: vault.members.filter((m) => m.status === 'Active') }} me={me} />
    </section>
  );
}
