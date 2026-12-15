import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { ApiError } from '../api/client';
import { ActiveCards } from '../components/ActiveCards';
import { getDashboard } from '../api/endpoints';
import type { AccountsSection, DashboardView, ExchangeRateView, InvestmentsSection, LeaseView, VaultView } from '../api/types';
import { HistoryChart } from '../components/HistoryChart';
import { dateTime, iban, money, percent } from '../format';
import { MortgageCard } from './mortgages/MortgageCard';
import { Icon } from '../components/Icon';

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
      <p className="page-intro">Your money, cards, loans and investments at a glance.</p>
      <Header rate={data.eurUsd} notifications={data.notifications} />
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
      {data.leasing && <Leasing leases={data.leasing} />}
      {data.investments && <Investments section={data.investments} />}
      {data.vaults && <Vaults vaults={data.vaults} />}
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
              <td>
                {a.name && <div>{a.name}</div>}
                <span className="mono">{iban(a.iban)}</span>
              </td>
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
      <p className="action-links">
        <Link className="action-link" to="/investments">See all, invest or change round-ups</Link>
        <Link className="action-link" to="/investments/round-ups">EDA feed</Link>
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

// SCR-05 header: "[Notification: 2] [EUR/USD: 1.08]" (ADR-D001, ADR-I012).
function Header({ rate, notifications }: { rate: ExchangeRateView | null; notifications: number }) {
  return (
    <p className="dashboard-header">
      {rate && (
        <span title={`ECB reference rate, ${rate.isStale ? 'last known, ' : ''}from ${dateTime(rate.asOf)}`}>
          {rate.base}/{rate.quote}: {rate.rate.toFixed(4)}
          {rate.isStale && <span className="badge">last known rate</span>}
        </span>
      )}{' '}
      <span className="badge" title="Shared vault withdrawals waiting for your vote">
        Notifications: {notifications}
      </span>
    </p>
  );
}

// SCR-05 "CAR LEASING" with [ Manage Leasing Contract ] (SCR-14).
function Leasing({ leases }: { leases: LeaseView[] }) {
  return (
    <section className="card" aria-labelledby="leasing-title">
      <h2 id="leasing-title">Car leasing</h2>
      {leases.length === 0 ? (
        <p className="muted">
          No car lease. <Link className="action-link" to="/leasing/catalog">Browse cars</Link>
        </p>
      ) : (
        <ul className="products">
          {leases.map((l) => (
            <li key={l.contractId}>
              <strong>{l.vehicleModel}</strong> <span className={`badge state-${l.state.toLowerCase()}`}>{l.state}</span>
              <br />
              Monthly: {money(l.monthlyFee, 'EUR')}
              {l.nextBillingDate && <> | Next due: {l.nextBillingDate}</>}
              <br />
              <Link className="action-link" to={`/leasing/${l.contractId}`}>Manage leasing contract</Link>
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}

// SCR-05 group accounts and [ Shared Vaults ] (SCR-17).
function Vaults({ vaults }: { vaults: VaultView[] }) {
  return (
    <section className="card" aria-labelledby="vaults-title">
      <h2 id="vaults-title">Shared vaults</h2>
      {vaults.length === 0 ? (
        <p className="muted">You are not in a shared vault yet.</p>
      ) : (
        <ul className="products">
          {vaults.map((v) => (
            <li key={v.vaultId}>
              {/* The whole row opens the vault. */}
              <Link className="product-row" to={`/vaults/${v.vaultId}`}>
                <span>
                  <strong>{v.name}</strong>
                  {v.status === 'Forming' ? (
                    <span className="badge state-forming">Inviting members</span>
                  ) : (
                    <> {v.balance === null ? <span className="muted">balance unavailable</span> : money(v.balance, 'EUR')}</>
                  )}
                  {v.pendingWithdrawals > 0 && (
                    <span className="muted">
                      {' '}
                      | {v.pendingWithdrawals} pending withdrawal{v.pendingWithdrawals === 1 ? '' : 's'}
                      {v.awaitingMyVote > 0 && `, ${v.awaitingMyVote} waiting for your vote`}
                    </span>
                  )}
                </span>
                <Icon name="right" />
              </Link>
            </li>
          ))}
        </ul>
      )}
      <Link className="button" to="/vaults">
        Shared Vaults
      </Link>
    </section>
  );
}
