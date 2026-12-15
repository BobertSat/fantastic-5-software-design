import { Link, useParams } from 'react-router-dom';
import { getMortgage, getMortgageHistory, type MortgageDetails, type StateTransitionView } from '../../api/mortgages';
import { useLoad } from '../../api/useLoad';
import { Section } from '../../components/Section';
import { dateTime, money } from '../../format';
import { ActiveMortgage } from './ActiveMortgage';
import { RateChoice, SignContract } from './ContractSteps';
import { StateBadge, term } from './mortgageFormat';
import { Rejection, ScoringReport } from './ScoringReport';

// One mortgage, showing the step its state allows (State pattern, Fig. 8):
// Approved -> SCR-07 result, SCR-08 rate choice, SCR-09 signing; Rejected -> SCR-07B; Active/Delinquent/Closed -> SCR-10.
export function MortgagePage() {
  const { id = '' } = useParams();
  const mortgage = useLoad(() => getMortgage(id));
  const history = useLoad(() => getMortgageHistory(id));

  function changed() {
    mortgage.reload();
    history.reload();
  }

  return (
    <div className="mortgage">
      <Link className="back-link" to="/mortgages">
        Back to my mortgages
      </Link>
      <Section error={mortgage.error} loaded={mortgage.data}>
        {(m) => (
          <>
            <h1>
              Mortgage {money(m.amount, 'EUR')} <StateBadge state={m.state} />
            </h1>
            <p className="muted">
              {term(m.termMonths)}, {m.purpose === 'Primary' ? 'home to live in' : 'buy to let'}, property {money(m.propertyValue, 'EUR')}
            </p>
            <Step mortgage={m} onChanged={changed} />
          </>
        )}
      </Section>
      <section className="card" aria-labelledby="history-title">
        <h2 id="history-title">History</h2>
        <Section error={history.error} loaded={history.data}>
          {(h) => <History items={h} />}
        </Section>
      </section>
    </div>
  );
}

function Step({ mortgage, onChanged }: { mortgage: MortgageDetails; onChanged: () => void }) {
  switch (mortgage.state) {
    case 'Rejected':
      return <Rejection mortgage={mortgage} />;
    case 'Approved':
      return (
        <>
          <section className="card" aria-labelledby="approved-title">
            <h2 id="approved-title">Approved</h2>
            <p className="success">Your application passed the automated credit checks.</p>
            {mortgage.scoring && <ScoringReport scoring={mortgage.scoring} />}
          </section>
          <RateChoice mortgage={mortgage} onChosen={onChanged} />
          {mortgage.rateType && <SignContract mortgage={mortgage} onSigned={onChanged} />}
        </>
      );
    case 'UnderReview':
      return <p className="muted">Your application is being checked.</p>;
    default:
      return <ActiveMortgage mortgage={mortgage} onChanged={onChanged} />;
  }
}

function History({ items }: { items: StateTransitionView[] }) {
  return (
    <ol className="history">
      {items.map((t, i) => (
        <li key={i}>
          <StateBadge state={t.to} /> {dateTime(t.at)}
          {t.reason && <span className="muted"> – {t.reason}</span>}
        </li>
      ))}
    </ol>
  );
}
