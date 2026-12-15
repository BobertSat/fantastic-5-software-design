import { useState, type FormEvent } from 'react';
import { Link, useParams } from 'react-router-dom';
import { ApiError } from '../../api/client';
import { getProfile } from '../../api/endpoints';
import { useLoad } from '../../api/useLoad';
import { decideWithdrawal, getVault, getWithdrawal, type Withdrawal, type WithdrawalDecision } from '../../api/vaults';
import { Section } from '../../components/Section';
import { dateTime, iban, money } from '../../format';
import { ChainSteps } from './ChainSteps';
import { Countdown, useNow } from './Countdown';
import { MemberName, memberNames, vaultError, WithdrawalBadge } from './vaultFormat';

// One withdrawal request, showing what its state allows (ADR-V003, ADR-V008): Pending -> SCR-19 the votes and the
// user's decision; Executed, Rejected or Expired -> SCR-20 the result.
export function WithdrawalPage() {
  const { id = '', wid = '' } = useParams();
  const withdrawal = useLoad(() => getWithdrawal(id, wid));
  const profile = useLoad(getProfile);
  const me = profile.data?.id;
  // Only for the members' names: if the vault can't be read, the page shows short ids instead.
  const vault = useLoad(() => getVault(id));
  const names = memberNames(vault.data);

  return (
    <div className="vaults">
      <Link className="back-link" to={`/vaults/${id}`}>
        Back to the vault
      </Link>
      <Section error={withdrawal.error ?? profile.error} loaded={me ? withdrawal.data : undefined}>
        {(w) => (
          <>
            <h1>
              Withdrawal of {money(w.amount, 'EUR')} <WithdrawalBadge status={w.status} />
            </h1>
            <Details withdrawal={w} me={me} names={names} />
            {w.status === 'Pending' ? <Decide withdrawal={w} me={me} onDecided={withdrawal.reload} /> : <Result withdrawal={w} me={me} names={names} />}
          </>
        )}
      </Section>
    </div>
  );
}

function Details({ withdrawal: w, me, names }: { withdrawal: Withdrawal; me?: string; names: Record<string, string> }) {
  const now = useNow();
  return (
    <section className="card" aria-labelledby="request-title">
      <h2 id="request-title">Request</h2>
      <dl className="facts">
        <dt>Requested by</dt>
        <dd>
          <MemberName userId={w.requestedBy} me={me} names={names} />
        </dd>
        <dt>To IBAN</dt>
        <dd>{iban(w.toIban)}</dd>
        <dt>Reason</dt>
        <dd>{w.reason}</dd>
        <dt>Approvals</dt>
        <dd>
          {w.approvals} of {w.required}
        </dd>
        {w.status === 'Pending' ? (
          <>
            <dt>Time left</dt>
            <dd>
              <Countdown expiresAt={w.expiresAt} now={now} />
            </dd>
          </>
        ) : (
          w.decidedAt && (
            <>
              <dt>Decided</dt>
              <dd>{dateTime(w.decidedAt)}</dd>
            </>
          )
        )}
      </dl>
      <h3>Votes</h3>
      <ul className="plain" aria-label="Votes">
        {w.votes.map((v) => (
          <li key={v.userId}>
            <MemberName userId={v.userId} me={me} names={names} /> {v.decision === 'Approve' ? 'approved' : 'rejected'}{' '}
            <span className="muted">{dateTime(v.at)}</span>
          </li>
        ))}
      </ul>
    </section>
  );
}

/** SCR-19: approve and sign, or reject; the requester can only cancel; someone who voted waits. */
function Decide({ withdrawal: w, me, onDecided }: { withdrawal: Withdrawal; me?: string; onDecided: () => void }) {
  const now = useNow(1_000);
  const [code, setCode] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const myVote = w.votes.find((v) => v.userId === me);
  const isRequester = w.requestedBy === me;
  const expired = new Date(w.expiresAt).getTime() <= now;

  async function decide(decision: WithdrawalDecision) {
    setError(null);
    setBusy(true);
    try {
      await decideWithdrawal(w.vaultId, w.id, decision, code);
      onDecided();
    } catch (e) {
      setError(vaultError(e));
      setCode('');
      // Expired, already voted or decided meanwhile: the reloaded request shows how it stands now.
      if (e instanceof ApiError && e.status === 409) {
        onDecided();
      }
    } finally {
      setBusy(false);
    }
  }

  if (myVote && !isRequester) {
    return (
      <section className="card" aria-labelledby="decision-title">
        <h2 id="decision-title">Your decision</h2>
        <p>
          You {myVote.decision === 'Approve' ? 'approved' : 'rejected'} this request. It waits for {w.required - w.approvals} more{' '}
          {w.required - w.approvals === 1 ? 'approval' : 'approvals'}.
        </p>
      </section>
    );
  }

  const off = busy || expired || code.length !== 6;
  const submit = (event: FormEvent) => {
    event.preventDefault();
    void decide(isRequester ? 'Reject' : 'Approve');
  };
  return (
    <form className="card" aria-label="Your decision" onSubmit={submit}>
      <h2>Your decision</h2>
      {isRequester ? (
        <p>Your request counts as your approval. You can cancel it until it is paid out; the reserved money is then released.</p>
      ) : (
        <p>Approving signs the payout with your code. One rejection ends the request, and the reserved money is released.</p>
      )}
      {expired && <p className="warning">The time to approve is over. The request will be closed and the money released.</p>}
      <label>
        Code from your authenticator app
        <input
          inputMode="numeric"
          autoComplete="one-time-code"
          pattern="[0-9]{6}"
          maxLength={6}
          required
          disabled={expired}
          value={code}
          onChange={(e) => setCode(e.target.value.replace(/\D/g, ''))}
        />
      </label>
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
      <div className="controls">
        {isRequester ? (
          <button type="submit" className="danger" disabled={off}>
            Cancel request
          </button>
        ) : (
          <>
            <button type="submit" disabled={off}>
              Approve and sign
            </button>
            <button type="button" className="danger" disabled={off} onClick={() => decide('Reject')}>
              Reject
            </button>
          </>
        )}
      </div>
    </form>
  );
}

/** SCR-20: paid out, stopped by a step of the chain, rejected by a member, or expired. */
function Result({ withdrawal: w, me, names }: { withdrawal: Withdrawal; me?: string; names: Record<string, string> }) {
  const rejecter = w.votes.find((v) => v.decision === 'Reject');
  return (
    <section className="card" aria-labelledby="result-title">
      <h2 id="result-title">Result</h2>
      {w.status === 'Executed' && (
        <>
          <ChainSteps failedStep={null} />
          <p className="success">
            {money(w.amount, 'EUR')} was paid to {iban(w.toIban)}.
          </p>
        </>
      )}
      {w.status === 'Rejected' && (
        <>
          {w.failedStep && <ChainSteps failedStep={w.failedStep} />}
          {rejecter && !w.failureReason ? (
            <p className="error">
              {rejecter.userId === w.requestedBy ? (
                <>Cancelled by the member who requested it{rejecter.userId === me && ' (you)'}.</>
              ) : (
                <>
                  Rejected by <MemberName userId={rejecter.userId} me={me} names={names} />.
                </>
              )}
            </p>
          ) : (
            <p className="error">{w.failureReason ?? 'The request was not paid out.'}</p>
          )}
          <p>Nothing was paid, and the reserved money was released.</p>
        </>
      )}
      {w.status === 'Expired' && (
        <p>Not enough members approved within 24 hours. Nothing was paid, and the reserved money was released.</p>
      )}
    </section>
  );
}
