import { Link } from 'react-router-dom';
import { getMortgages, type MortgageListItem } from '../../api/mortgages';
import { useLoad } from '../../api/useLoad';
import { Section } from '../../components/Section';
import { money } from '../../format';
import { day, StateBadge, term } from './mortgageFormat';

// The customer's mortgages, newest first, and the way to apply (SCR-06).
export function MortgagesPage() {
  const mortgages = useLoad(getMortgages);

  return (
    <div className="mortgages">
      <h1>Mortgages</h1>
      <p>
        <Link to="/mortgages/apply">Apply for a mortgage</Link>
      </p>
      <section className="card" aria-labelledby="my-mortgages-title">
        <h2 id="my-mortgages-title">My mortgages</h2>
        <Section error={mortgages.error} loaded={mortgages.data}>
          {(list) => <MortgageList mortgages={list} />}
        </Section>
      </section>
    </div>
  );
}

function MortgageList({ mortgages }: { mortgages: MortgageListItem[] }) {
  if (mortgages.length === 0) {
    return <p className="muted">You have no mortgage applications yet.</p>;
  }
  return (
    <table>
      <thead>
        <tr>
          <th>Applied</th>
          <th>State</th>
          <th className="num">Loan</th>
          <th className="num">Still to repay</th>
          <th className="num">Monthly</th>
          <th>Next due</th>
          <th />
        </tr>
      </thead>
      <tbody>
        {mortgages.map((m) => (
          <tr key={m.id}>
            <td>
              {day(m.createdAt.slice(0, 10))} <span className="muted">{term(m.termMonths)}</span>
            </td>
            <td>
              <StateBadge state={m.state} />
            </td>
            <td className="num">{money(m.amount, 'EUR')}</td>
            <td className="num">{money(m.remainingPrincipal, 'EUR')}</td>
            <td className="num">{m.monthlyPayment === null ? '—' : money(m.monthlyPayment, 'EUR')}</td>
            <td>{m.nextDueDate ? day(m.nextDueDate) : '—'}</td>
            <td>
              <Link to={`/mortgages/${m.id}`} aria-label={`Open the mortgage applied on ${day(m.createdAt.slice(0, 10))}`}>
                Open
              </Link>
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
