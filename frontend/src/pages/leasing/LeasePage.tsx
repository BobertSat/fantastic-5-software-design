import { useState, type FormEvent } from 'react';
import { Link, useParams } from 'react-router-dom';
import { ApiError } from '../../api/client';
import { getAccounts } from '../../api/endpoints';
import { approveLease, getLease, getVehicles, type LeasingContract, type Vehicle } from '../../api/leasing';
import type { AccountView } from '../../api/types';
import { useLoad } from '../../api/useLoad';
import { Section } from '../../components/Section';
import { iban, money } from '../../format';
import { ApprovalChecks } from './ApprovalChecks';
import { coverLabel, day, km, leasingError, StateBadge } from './leasingFormat';

// One lease, showing the step its state allows (ADR-L001, ADR-L008):
// Draft -> SCR-13 quote and acceptance; Rejected -> the refusal and which check said no; Active/Closed -> SCR-14.
export function LeasePage() {
  const { id = '' } = useParams();
  const lease = useLoad(() => getLease(id));
  const vehicles = useLoad(getVehicles);
  const accounts = useLoad(getAccounts);
  // Set when this page approved it, to show SCR-13's result once above SCR-14.
  const [justApproved, setJustApproved] = useState(false);

  return (
    <div className="leasing">
      <Link className="back-link" to="/leasing">
        Back to my leases
      </Link>
      <Section error={lease.error} loaded={lease.data}>
        {(l) => {
          const vehicle = vehicles.data?.find((v) => v.id === l.vehicleId);
          const account = accounts.data?.find((a) => a.id === l.accountId);
          return (
            <>
              <h1>
                {vehicle?.model ?? 'Car'} lease <StateBadge state={l.status} />
              </h1>
              <Step
                lease={l}
                vehicle={vehicle}
                account={account}
                justApproved={justApproved}
                onApproved={() => {
                  setJustApproved(true);
                  lease.reload();
                }}
                onStale={lease.reload}
              />
            </>
          );
        }}
      </Section>
    </div>
  );
}

interface StepProps {
  lease: LeasingContract;
  vehicle?: Vehicle;
  account?: AccountView;
  justApproved: boolean;
  onApproved: () => void;
  onStale: () => void;
}

function Step({ lease, vehicle, account, justApproved, onApproved, onStale }: StepProps) {
  switch (lease.status) {
    case 'Draft':
      return <Quote lease={lease} account={account} onApproved={onApproved} onStale={onStale} />;
    case 'Rejected':
      return <Rejected lease={lease} />;
    default:
      return (
        <>
          {justApproved && (
            <section className="card" aria-labelledby="approved-title">
              <h2 id="approved-title">All checks passed</h2>
              <ApprovalChecks outcome={{ kind: 'passed' }} />
              <p className="success">
                Your lease is active. The down payment and the first monthly fee were paid from {account ? iban(account.iban) : 'your account'}.
              </p>
            </section>
          )}
          <ActiveLease lease={lease} vehicle={vehicle} account={account} />
        </>
      );
  }
}

/** SCR-13: the quote, the three checks still to run, and acceptance with the authenticator code. */
function Quote({ lease, account, onApproved, onStale }: { lease: LeasingContract; account?: AccountView; onApproved: () => void; onStale: () => void }) {
  const [code, setCode] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setError(null);
    setBusy(true);
    try {
      const result = await approveLease(lease.id, code);
      if (result.status === 'Active') {
        onApproved();
      } else {
        // Rejected: the reloaded contract carries the reason and the check (ADR-L004).
        onStale();
      }
    } catch (e) {
      setError(leasingError(e));
      setCode('');
      if (e instanceof ApiError && e.status === 409) {
        onStale();
      }
    } finally {
      setBusy(false);
    }
  }

  return (
    <>
      <section className="card" aria-labelledby="quote-title">
        <h2 id="quote-title">Your quote</h2>
        <p className="amount-line">
          <strong>{money(lease.monthlyFee, 'EUR')}</strong> a month for {lease.termMonths} months
        </p>
        <Terms lease={lease} />
        <p>
          Due when you accept: down payment {money(lease.downPayment, 'EUR')} + first monthly fee {money(lease.monthlyFee, 'EUR')} ={' '}
          <strong>{money(lease.downPayment + lease.monthlyFee, 'EUR')}</strong>, from {account ? iban(account.iban) : 'your account'}.
        </p>
      </section>
      <form className="card" aria-label="Accept the agreement" onSubmit={submit}>
        <h2>Approval</h2>
        <ApprovalChecks outcome={{ kind: 'pending' }} />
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
        <button type="submit" disabled={busy || code.length !== 6}>
          {busy ? 'Checking…' : 'Accept agreement and authorize the first payment'}
        </button>
        <p className="muted">If any check refuses, the lease is not activated and nothing is charged.</p>
      </form>
    </>
  );
}

function Rejected({ lease }: { lease: LeasingContract }) {
  return (
    <section className="card" aria-labelledby="rejected-title">
      <h2 id="rejected-title">Not approved</h2>
      <p className="error">{lease.rejectionReason ?? 'One of the approval checks refused this lease.'}</p>
      {/* Without failedCheck (an older API, or a reason the API doesn't know) the reason alone says why. */}
      {lease.failedCheck && <ApprovalChecks outcome={{ kind: 'failed', check: lease.failedCheck }} />}
      <p>Nothing was charged, and this quote can't be accepted again.</p>
      <Link className="button" to="/leasing/catalog">
        Choose a car again
      </Link>
    </section>
  );
}

/** SCR-14, without the mileage tracker, documents, claim button and plate (ADR-L006). */
function ActiveLease({ lease, vehicle, account }: { lease: LeasingContract; vehicle?: Vehicle; account?: AccountView }) {
  return (
    <section className="card" aria-labelledby="lease-title">
      <h2 id="lease-title">{lease.status === 'Closed' ? 'Lease finished' : 'Active lease'}</h2>
      <dl className="facts">
        <dt>Monthly fee</dt>
        <dd>{money(lease.monthlyFee, 'EUR')}</dd>
        <dt>Next payment</dt>
        <dd>{lease.nextBillingDate ? day(lease.nextBillingDate) : 'None, all payments are made'}</dd>
        <dt>Payments made</dt>
        <dd>
          {lease.paymentsMade} of {lease.termMonths}
        </dd>
        <dt>Direct debit from</dt>
        <dd>{account ? iban(account.iban) : 'your account'}</dd>
        {vehicle && (
          <>
            <dt>Car</dt>
            <dd>
              {vehicle.model} <span className="muted">(VIN {vehicle.vin})</span>
            </dd>
          </>
        )}
      </dl>
      <Terms lease={lease} />
    </section>
  );
}

function Terms({ lease }: { lease: LeasingContract }) {
  return (
    <dl className="facts">
      <dt>Duration</dt>
      <dd>{lease.termMonths} months</dd>
      <dt>Kilometre limit</dt>
      <dd>{km(lease.annualKm)} a year</dd>
      <dt>Insurance</dt>
      <dd>
        {coverLabel(lease)} <span className="muted">({money(lease.insuranceMonthlyPrice, 'EUR')} of the monthly fee)</span>
      </dd>
      <dt>Down payment</dt>
      <dd>{money(lease.downPayment, 'EUR')}</dd>
      <dt>Value at the end</dt>
      <dd>{money(lease.residualValue, 'EUR')}</dd>
    </dl>
  );
}
