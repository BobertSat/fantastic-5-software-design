import { useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { getProfile } from '../../api/endpoints';
import { useLoad } from '../../api/useLoad';
import { acceptInvitation, declineInvitation, getVaults, type Vault } from '../../api/vaults';
import { Section } from '../../components/Section';
import { money } from '../../format';
import { activeMembers, MemberName, myStatus, vaultError, VaultBadge } from './vaultFormat';

// The customer's vaults and open invitations, and the id others need to invite them (there is no lookup by e-mail, ADR-V008).
export function VaultsPage() {
  const profile = useLoad(getProfile);
  const vaults = useLoad(getVaults);
  const me = profile.data?.id;

  return (
    <div className="vaults">
      <h1>Shared vaults</h1>
      <Link className="button" to="/vaults/new">
        Create a vault
      </Link>
      {me && <MemberId id={me} />}
      <Section error={vaults.error ?? profile.error} loaded={me ? vaults.data : undefined}>
        {(list) => (
          <>
            <Invitations vaults={list.filter((v) => myStatus(v, me) === 'Invited')} onAnswered={vaults.reload} />
            <MyVaults vaults={list.filter((v) => myStatus(v, me) === 'Active')} me={me} />
          </>
        )}
      </Section>
    </div>
  );
}

function MemberId({ id }: { id: string }) {
  const [copied, setCopied] = useState(false);

  async function copy() {
    try {
      await navigator.clipboard.writeText(id);
      setCopied(true);
    } catch {
      // No clipboard (an insecure page or an old browser): the id is on screen to copy by hand.
      setCopied(false);
    }
  }

  return (
    <section className="card" aria-labelledby="member-id-title">
      <h2 id="member-id-title">Your member id</h2>
      <p className="inline">
        <code>{id}</code>
        <button type="button" onClick={copy}>
          {copied ? 'Copied' : 'Copy'}
        </button>
      </p>
      <p className="muted">To join a vault, send this id to its admin. They invite you with it, and the invitation appears here.</p>
    </section>
  );
}

function Invitations({ vaults, onAnswered }: { vaults: Vault[]; onAnswered: () => void }) {
  const navigate = useNavigate();
  const [busy, setBusy] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  if (vaults.length === 0) {
    return null;
  }

  async function answer(vault: Vault, accept: boolean) {
    setBusy(vault.id);
    setError(null);
    try {
      if (accept) {
        await acceptInvitation(vault.id);
        navigate(`/vaults/${vault.id}`);
      } else {
        await declineInvitation(vault.id);
        onAnswered();
      }
    } catch (e) {
      setError(vaultError(e));
      onAnswered();
    } finally {
      setBusy(null);
    }
  }

  return (
    <section className="card" aria-labelledby="invitations-title">
      <h2 id="invitations-title">Invitations</h2>
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
      <ul className="plain">
        {vaults.map((v) => (
          <li key={v.id} className="inline">
            <span>
              <strong>{v.name}</strong>, from <MemberName userId={v.createdBy} />. {v.threshold} approvals are needed to pay out.
            </span>
            <button type="button" disabled={busy !== null} onClick={() => answer(v, true)} aria-label={`Accept the invitation to ${v.name}`}>
              Accept
            </button>
            <button type="button" className="secondary" disabled={busy !== null} onClick={() => answer(v, false)} aria-label={`Decline the invitation to ${v.name}`}>
              Decline
            </button>
          </li>
        ))}
      </ul>
    </section>
  );
}

function MyVaults({ vaults, me }: { vaults: Vault[]; me?: string }) {
  return (
    <section className="card" aria-labelledby="my-vaults-title">
      <h2 id="my-vaults-title">My vaults</h2>
      {vaults.length === 0 ? (
        <p className="muted">You are not in a vault yet. Create one, or ask a vault admin to invite you.</p>
      ) : (
        <table>
          <thead>
            <tr>
              <th>Vault</th>
              <th>State</th>
              <th>Members</th>
              <th className="num">Balance</th>
              <th />
            </tr>
          </thead>
          <tbody>
            {vaults.map((v) => (
              <tr key={v.id}>
                <td>
                  {v.name} {v.createdBy === me && <span className="muted">(you are the admin)</span>}
                </td>
                <td>
                  <VaultBadge status={v.status} />
                </td>
                <td>{activeMembers(v)}</td>
                <td className="num">{v.balance === null ? '—' : money(v.balance, v.currency)}</td>
                <td>
                  <Link to={`/vaults/${v.id}`} aria-label={`Open ${v.name}`}>
                    Open
                  </Link>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </section>
  );
}
