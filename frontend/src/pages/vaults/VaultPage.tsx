import { useState, type FormEvent } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { ApiError } from '../../api/client';
import { getProfile } from '../../api/endpoints';
import { useLoad } from '../../api/useLoad';
import {
  acceptInvitation,
  declineInvitation,
  finalizeVault,
  getVault,
  getWithdrawals,
  inviteMember,
  type Vault,
  type Withdrawal,
} from '../../api/vaults';
import { Section } from '../../components/Section';
import { TextField } from '../../components/TextField';
import { iban, money } from '../../format';
import { Countdown, useNow } from './Countdown';
import {
  activeMembers,
  invalidEmail,
  isAdmin,
  MemberName,
  memberNames,
  memberStatusLabels,
  MinActiveMembers,
  myStatus,
  parseEmail,
  vaultError,
  VaultBadge,
  WithdrawalBadge,
} from './vaultFormat';

// One vault, showing what its state allows (ADR-V001, ADR-V008): Forming -> SCR-16 members and invitations;
// Active -> SCR-17 the vault's account and its withdrawal requests.
export function VaultPage() {
  const { id = '' } = useParams();
  const vault = useLoad(() => getVault(id));
  const profile = useLoad(getProfile);
  const me = profile.data?.id;

  return (
    <div className="vaults">
      <Link className="back-link" to="/vaults">
        Back to my vaults
      </Link>
      <Section error={vault.error ?? profile.error} loaded={me ? vault.data : undefined}>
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

/** "1 more member", "2 more members". */
function plural(count: number, noun: string) {
  return `${count} ${noun}${count === 1 ? '' : 's'}`;
}

/**
 * What the admin still has to do to reach the members a vault needs (the Members box shows how many): people already
 * invited only need to accept, so they count before anyone new has to be invited.
 */
function missingMembers(needed: number, invited: number) {
  const waiting = Math.min(needed, invited);
  const toInvite = needed - waiting;
  if (waiting === 0) {
    return `Invite ${plural(toInvite, 'more member')}.`;
  }
  return toInvite === 0
    ? `Waiting for ${plural(waiting, 'invited member')} to accept.`
    : `Waiting for ${plural(waiting, 'invited member')}. Invite ${toInvite} more.`;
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
              <MemberName userId={m.userId} me={me} names={memberNames(vault)} />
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
        <div className="vault-progress">
          <p>
            <strong>
              {Math.min(accepted, MinActiveMembers)} of {MinActiveMembers}
            </strong>{' '}
            members needed have joined
            {accepted < MinActiveMembers && <span className="muted"> · {plural(MinActiveMembers - accepted, 'more member')} to go</span>}
          </p>
          <div className="progress-bar" aria-hidden="true">
            <span style={{ width: `${Math.min(100, (accepted / MinActiveMembers) * 100)}%` }} />
          </div>
          <p className="muted">Withdrawals from this vault will need {plural(vault.threshold, 'member')} to approve.</p>
        </div>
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
  const [email, setEmail] = useState('');
  const [fieldError, setFieldError] = useState<string[] | undefined>();
  const [error, setError] = useState<string | null>(null);
  const [done, setDone] = useState(false);
  const [busy, setBusy] = useState(false);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setError(null);
    setDone(false);
    const address = parseEmail(email);
    if (!address) {
      setFieldError([invalidEmail]);
      return;
    }
    setFieldError(undefined);
    setBusy(true);
    try {
      await inviteMember(vault.id, address);
      setEmail('');
      setDone(true);
      onChanged();
    } catch (e) {
      // "No verified customer with this e-mail" belongs next to the field; anything else under the form.
      if (e instanceof ApiError && e.fields.email) {
        setFieldError(e.fields.email);
      } else {
        setError(vaultError(e));
      }
    } finally {
      setBusy(false);
    }
  }

  return (
    <form className="card" aria-label="Invite a member" onSubmit={submit} noValidate>
      <h2>Invite a member</h2>
      <TextField
        label="E-mail"
        type="email"
        value={email}
        onChange={setEmail}
        errors={fieldError}
        hint="The e-mail they use for EuroGlobe. They must have finished sign-up."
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
      ? missingMembers(MinActiveMembers - accepted, vault.members.filter((m) => m.status === 'Invited').length)
      : vault.threshold > accepted
        ? `Withdrawals will need ${vault.threshold} approvals, so at least ${vault.threshold} members must join. ${accepted} have so far.`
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
      <p>Finalizing opens the vault's shared account. After that no one else can join, and invitations nobody answered are closed.</p>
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

/** SCR-17: the vault's account, its withdrawal requests and its members. */
function ActiveVault({ vault, me }: { vault: Vault; me?: string }) {
  const withdrawals = useLoad(() => getWithdrawals(vault.id));
  const now = useNow();
  const reserved = vault.balance !== null && vault.availableBalance !== null ? vault.balance - vault.availableBalance : null;
  return (
    <>
      <section className="card" aria-labelledby="account-title">
        <h2 id="account-title">Vault account</h2>
        <dl className="facts">
          <dt>Balance</dt>
          <dd>{vault.balance === null ? 'Not available right now' : money(vault.balance, vault.currency)}</dd>
          <dt>Available</dt>
          <dd>
            {vault.availableBalance === null ? 'Not available right now' : money(vault.availableBalance, vault.currency)}
            {reserved !== null && reserved > 0 && <span className="muted"> ({money(reserved, vault.currency)} reserved by open requests)</span>}
          </dd>
          <dt>IBAN</dt>
          <dd>{vault.iban ? iban(vault.iban) : 'Not available right now'}</dd>
          <dt>Approvals needed</dt>
          <dd>
            {vault.threshold} of {activeMembers(vault)} members
          </dd>
        </dl>
        <p className="muted">
          To add money, <Link to="/transfers/new">transfer</Link> from one of your accounts to the vault's IBAN.
        </p>
        <Link className="button" to={`/vaults/${vault.id}/withdraw`}>
          Request a withdrawal
        </Link>
      </section>
      <section className="card" aria-labelledby="requests-title">
        <h2 id="requests-title">Withdrawal requests</h2>
        <Section error={withdrawals.error} loaded={withdrawals.data}>
          {(list) => <Requests withdrawals={list} me={me} now={now} />}
        </Section>
      </section>
      <section className="card" aria-labelledby="active-members-title">
        <h2 id="active-members-title">Members</h2>
        <Members vault={{ ...vault, members: vault.members.filter((m) => m.status === 'Active') }} me={me} />
        <p className="muted">Members can't be added to an active vault.</p>
      </section>
    </>
  );
}

function Requests({ withdrawals, me, now }: { withdrawals: Withdrawal[]; me?: string; now: number }) {
  if (withdrawals.length === 0) {
    return <p className="muted">No withdrawals have been requested yet.</p>;
  }
  return (
    <table aria-label="Withdrawal requests">
      <thead>
        <tr>
          <th>Requested by</th>
          <th className="num">Amount</th>
          <th>Reason</th>
          <th>State</th>
          <th>Approvals</th>
          <th>Time left</th>
          <th />
        </tr>
      </thead>
      <tbody>
        {withdrawals.map((w) => (
          <tr key={w.id}>
            <td>
              <MemberName userId={w.requestedBy} me={me} />
            </td>
            <td className="num">{money(w.amount, 'EUR')}</td>
            <td>{w.reason}</td>
            <td>
              <WithdrawalBadge status={w.status} />
            </td>
            <td>
              {w.approvals} of {w.required}
            </td>
            <td>{w.status === 'Pending' ? <Countdown expiresAt={w.expiresAt} now={now} /> : '—'}</td>
            <td>
              <Link to={`/vaults/${w.vaultId}/withdrawals/${w.id}`} aria-label={`Open the ${money(w.amount, 'EUR')} request: ${w.reason}`}>
                {w.status === 'Pending' && !w.votes.some((v) => v.userId === me) ? 'Decide' : 'Open'}
              </Link>
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
