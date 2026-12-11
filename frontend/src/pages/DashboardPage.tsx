import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { ApiError } from '../api/client';
import { ActiveCards } from '../components/ActiveCards';
import { getDashboard } from '../api/endpoints';
import type { AccountsSection, DashboardView, InvestmentsSection } from '../api/types';
import { HistoryChart } from '../components/HistoryChart';
import { iban, money, percent } from '../format';
import { MortgageCard } from './mortgages/MortgageCard';

// SCR-05: balances, investments and the yield estimate from one call (ADR-D001). A section the API
// could not load is null and listed in `unavailable`; we show the rest instead of failing the page.
export function DashboardPage() {
  const [data, setData] = useState<DashboardView | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let active = true;
    getDashboard()
      .then((view) => {
        if (active) {
          setData(view);
        }
      })
      .catch((e: unknown) => {
        if (active) {
          setError(e instanceof ApiError ? e.message : 'Cannot reach the server. Is the API running?');
        }
      });
    return () => {
      active = false;
    };
  }, []);

  if (error) {
    return (
      <p className="error" role="alert">
        {error}
      </p>
    );
  }
  if (!data) {
    return <p className="muted">Loading your dashboard…</p>;
  }

  return (
    <div className="dashboard">
      <h1>Overview</h1>
      <Link className="button" to="/transfers/new">
        + New Transfer
      </Link>
      {data.unavailable.length > 0 && (
        <p className="warning" role="status">
          Some information is temporarily unavailable: {data.unavailable.join(', ')}.
        </p>
      )}
      {data.accounts && <Accounts section={data.accounts} />}
      <MortgageCard />
      {data.investments && <Investments section={data.investments} />}
      <ActiveCards />
    </div>
  );
}

function Accounts({ section }: { section: AccountsSection }) {
  if (section.accounts.length === 0) {
    return (
      <section className="card" aria-labelledby="accounts-title">
        <h2 id="accounts-title">Accounts</h2>
        <p className="muted">You have no accounts yet.</p>
      </section>
    );
  }
  return (
    <section className="card" aria-labelledby="accounts-title">
      <h2 id="accounts-title">Accounts</h2>
      <div className="totals">
        {section.totals.map((t) => (
          <div key={t.currency} className="total">
            <span className="amount">{money(t.balance, t.currency)}</span>
            <span className="muted">available {money(t.availableBalance, t.currency)}</span>
          </div>
        ))}
      </div>
      <table>
        <thead>
          <tr>
            <th>Account</th>
            <th>Type</th>
            <th className="num">Balance</th>
            <th className="num">Available</th>
          </tr>
        </thead>
        <tbody>
          {section.accounts.map((a) => (
            <tr key={a.id}>
              <td className="mono">{iban(a.iban)}</td>
              <td>
                {a.type}
                {a.status !== 'Active' && <span className="badge">{a.status}</span>}
              </td>
              <td className="num">{money(a.balance, a.currency)}</td>
              <td className="num">{money(a.availableBalance, a.currency)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </section>
  );
}

function Investments({ section }: { section: InvestmentsSection }) {
  const gainClass = section.profitEur >= 0 ? 'gain' : 'loss';
  return (
    <section className="card" aria-labelledby="investments-title">
      <h2 id="investments-title">Investments</h2>
      <p>
        <Link to="/investments">See all, invest or change round-ups</Link> · <Link to="/investments/round-ups">EDA feed</Link>
      </p>
      <div className="totals">
        <div className="total">
          <span className="amount">{money(section.valueEur, 'EUR')}</span>
          <span className="muted">put in {money(section.investedEur, 'EUR')}</span>
        </div>
        <div className="total">
          <span className={`amount ${gainClass}`}>
            {money(section.profitEur, 'EUR')} ({percent(section.profitPercent)})
          </span>
          <span className="muted">profit</span>
        </div>
        <div className="total">
          <span className="amount">{money(section.roundUpsInvestedEur, 'EUR')}</span>
          <span className="muted">saved via round-ups (round-ups {section.roundUpsEnabled ? 'on' : 'off'})</span>
        </div>
      </div>
      {!section.pricesComplete && <p className="warning">Some prices are missing, so the value may be incomplete.</p>}

      {section.allocations.length > 0 && (
        <table>
          <thead>
            <tr>
              <th>Asset</th>
              <th className="num">Value</th>
              <th className="num">Share</th>
            </tr>
          </thead>
          <tbody>
            {section.allocations.map((a) => (
              <tr key={a.asset}>
                <td>
                  {a.name} <span className="muted">{a.asset}</span>
                </td>
                <td className="num">{a.valueEur === null ? '—' : money(a.valueEur, 'EUR')}</td>
                <td className="num">{a.percent === null ? '—' : `${a.percent.toFixed(1)}%`}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}

      <h3>History</h3>
      <HistoryChart points={section.history} />

      <h3>Yield estimate</h3>
      {section.yieldEstimate ? (
        <p>
          At the market return of the last {section.yieldEstimate.basedOnDays} days, about{' '}
          <strong>{percent(section.yieldEstimate.annualPercent)}</strong> a year: {money(section.yieldEstimate.projectedValueEur, 'EUR')} in
          one year. <span className="muted">An extrapolation of the past, not a promise.</span>
        </p>
      ) : (
        <p className="muted">Available after 30 days of history.</p>
      )}
    </section>
  );
}
