import { Link } from 'react-router-dom';
import { getMortgages, type MortgageListItem } from '../../api/mortgages';
import { useLoad } from '../../api/useLoad';
import { EmptyState } from '../../components/EmptyState';
import { Section } from '../../components/Section';
import { money } from '../../format';
import { day, StateBadge, term } from './mortgageFormat';

// The customer's mortgages, newest first, and the way to apply (SCR-06).
export function MortgagesPage() {
  const mortgages = useLoad(getMortgages);

  return (
    <div className="mortgages">
      <h1>Mortgages</h1>
      <p className="page-intro">Finance your home with a fixed or a variable rate, and repay early at no extra cost.</p>
      <Link className="button" to="/mortgages/apply">
        Apply for a mortgage
      </Link>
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
    return (
      <EmptyState icon="home" title="You have no mortgage applications yet.">
        Find out what you could borrow for your home. You see our decision and can compare a fixed and a variable rate
        before you sign anything.
      </EmptyState>
    );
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
