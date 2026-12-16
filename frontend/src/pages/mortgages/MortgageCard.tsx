import { Link } from 'react-router-dom';
import { getMortgages, type MortgageListItem } from '../../api/mortgages';
import { useLoad } from '../../api/useLoad';
import { money } from '../../format';
import { rate, StateBadge } from './mortgageFormat';

const open = new Set(['Approved', 'Active', 'Delinquent']);

/**
 * The SCR-05 "Smart mortgage" card: "Principal | Rate (Var) | Next payment" and "View details / Amortize early".
 * Loads its own data, so a mortgage problem never hides the rest of the dashboard (like ADR-D001's sections).
 */
export function MortgageCard() {
  const mortgages = useLoad(getMortgages);
  const shown = (mortgages.data ?? []).filter((m) => open.has(m.state));

  return (
    <section className="card" aria-labelledby="mortgage-card-title">
      <h2 id="mortgage-card-title">Smart mortgage</h2>
      {mortgages.error && <p className="muted">Mortgages are temporarily unavailable.</p>}
      {mortgages.data && shown.length === 0 && (
        <p className="muted">
          No mortgage yet. <Link className="action-link" to="/mortgages/apply">See what you could borrow</Link>
        </p>
      )}
      {shown.map((m) => (
        <MortgageLine key={m.id} mortgage={m} />
      ))}
    </section>
  );
}

function MortgageLine({ mortgage: m }: { mortgage: MortgageListItem }) {
  return (
    <div className="product">
      <p>
        <StateBadge state={m.state} /> Principal {money(m.remainingPrincipal, 'EUR')}
        {m.annualRate !== null && (
          <>
            {' '}
            | Rate {rate(m.annualRate)} ({m.rateType === 'Variable' ? 'Var' : 'Fixed'})
          </>
        )}
        {m.monthlyPayment !== null && m.state !== 'Approved' && <> | Next {money(m.monthlyPayment, 'EUR')}</>}
      </p>
      <Link className="action-link" to={`/mortgages/${m.id}`}>{m.state === 'Approved' ? 'Continue to signing' : 'View details / Repay early'}</Link>
    </div>
  );
}
