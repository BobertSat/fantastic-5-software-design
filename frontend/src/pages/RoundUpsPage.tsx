import { useState, type CSSProperties, type FormEvent } from 'react';
import { Link } from 'react-router-dom';
import { ApiError, errorMessage } from '../api/client';
import { downloadStatement, getAccounts, getAssets, getRoundUps, getRoundUpSettings, saveRoundUpSettings } from '../api/endpoints';
import type { AssetView, RoundUpAllocation, RoundUpSettingsView, RoundUpView } from '../api/types';
import { useLoad } from '../api/useLoad';
import { Section } from '../components/Section';
import { dateTime, iban, money, units } from '../format';
import { investableAccounts } from './InvestmentsPage';

// Round-up settings (SCR-21: on/off, multiplier, how the money is split; ADR-I006) and the SCR-24 event feed: what
// happened to each round-up and what it bought, with the tax CSV export (ADR-I011). The split must add up to 100 %.
export function RoundUpsPage() {
  const settings = useLoad(getRoundUpSettings);
  const assets = useLoad(getAssets);
  const roundUps = useLoad(() => getRoundUps(20));
  const accounts = useLoad(getAccounts);
  // Where the API charges a round-up when the card's own account can't take it (not EUR, shared or blocked).
  const fallback = accounts.data && investableAccounts(accounts.data)[0];

  return (
    <div className="round-ups">
      <Link className="back-link" to="/investments">
        Back to investments
      </Link>
      <h1>Card round-ups</h1>
      <p className="page-intro">Invest a little with every card payment, without thinking about it.</p>
      <section className="card" aria-labelledby="settings-title">
        <h2 id="settings-title">Settings</h2>
        <p className="muted">
          Every card payment is rounded up to the next whole euro, and the difference (times the multiplier) is invested.
        </p>
        {fallback && (
          <p className="muted">
            Each round-up is charged to the account of the card you paid with. If that account can't take it (not EUR, or blocked), it is charged to {iban(fallback.iban)}.
          </p>
        )}
        {accounts.data && !fallback && <p className="muted">Round-ups need an active EUR account.</p>}
        <Section error={settings.error ?? assets.error} loaded={settings.data && assets.data ? { s: settings.data, a: assets.data } : undefined}>
          {({ s, a }) => <SettingsForm settings={s} assets={a} />}
        </Section>
      </section>
      <section className="card" aria-labelledby="history-title">
        <h2 id="history-title">History</h2>
        <StatementExport />
        <Section error={roundUps.error} loaded={roundUps.data}>
          {(r) => <History roundUps={r} />}
        </Section>
      </section>
    </div>
  );
}

function SettingsForm({ settings, assets }: { settings: RoundUpSettingsView; assets: AssetView[] }) {
  const [enabled, setEnabled] = useState(settings.enabled);
  const [multiplier, setMultiplier] = useState(settings.multiplier);
  // One text box per asset; an asset that isn't in the split starts empty.
  const toSplit = (saved: RoundUpAllocation[]) =>
    Object.fromEntries(assets.map((a) => [a.symbol, String(saved.find((x) => x.asset === a.symbol)?.percent ?? '')]));
  const [split, setSplit] = useState<Record<string, string>>(() => toSplit(settings.allocations));
  // The API checks the split even when round-ups are off, so switching off sends the last saved split if the boxes don't add up.
  const [savedSplit, setSavedSplit] = useState(settings.allocations);
  const [error, setError] = useState<string | null>(null);
  const [saved, setSaved] = useState(false);
  const [busy, setBusy] = useState(false);

  const allocations = Object.entries(split)
    .map(([asset, value]) => ({ asset, percent: Number(value.replace(',', '.')) }))
    .filter((a) => a.percent > 0);
  // Rounded, so 33.33 + 66.67 shows as exactly 100.
  const total = Math.round(allocations.reduce((sum, a) => sum + a.percent, 0) * 100) / 100;
  const splitNeeded = enabled && total !== 100;
  const multipliers = Array.from({ length: settings.maxMultiplier - settings.minMultiplier + 1 }, (_, i) => settings.minMultiplier + i);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setError(null);
    setSaved(false);
    setBusy(true);
    try {
      const view = await saveRoundUpSettings({ enabled, multiplier, allocations: total === 100 ? allocations : savedSplit });
      setSavedSplit(view.allocations);
      setSplit(toSplit(view.allocations));
      setSaved(true);
    } catch (e) {
      setError(e instanceof ApiError && e.code === 'KYC_NOT_VERIFIED' ? 'Finish identity verification (2FA setup) before turning on round-ups.' : errorMessage(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <form className="roundup-form" onSubmit={submit} aria-label="Round-up settings">
      <label className="checkbox">
        <input type="checkbox" checked={enabled} onChange={(e) => setEnabled(e.target.checked)} />
        Round up my card payments and invest the difference
      </label>
      {/* A slider over the whole numbers the API allows (1-10×), with the choice and an example from SCR-22's receipt. */}
      <div className="field slider-field">
        <div className="slider-head">
          <label htmlFor="round-up-multiplier">Multiplier</label>
          <strong>{multiplier}×</strong>
        </div>
        <input
          id="round-up-multiplier"
          className="slider"
          type="range"
          min={settings.minMultiplier}
          max={settings.maxMultiplier}
          step={1}
          value={multiplier}
          aria-valuetext={`${multiplier}×`}
          style={{ '--fill': `${((multiplier - settings.minMultiplier) / (settings.maxMultiplier - settings.minMultiplier || 1)) * 100}%` } as CSSProperties}
          onChange={(e) => setMultiplier(Number(e.target.value))}
        />
        <div className="slider-ticks" aria-hidden="true">
          {multipliers.map((m) => (
            <span key={m}>{m}×</span>
          ))}
        </div>
        <span className="hint">
          At {multiplier}×, a {money(2.4, 'EUR')} payment (rounded up by {money(0.6, 'EUR')}) invests {money(0.6 * multiplier, 'EUR')}.
        </span>
      </div>
      <fieldset>
        <legend>Split</legend>
        {assets.map((a) => (
          <label key={a.symbol} className="split">
            <span>
              {a.name} ({a.symbol})
            </span>
            <input
              inputMode="decimal"
              aria-label={`${a.name} percent`}
              value={split[a.symbol]}
              onChange={(e) => setSplit((s) => ({ ...s, [a.symbol]: e.target.value }))}
            />
            <span>%</span>
          </label>
        ))}
        <p className={splitNeeded ? 'field-error' : 'muted'}>
          Total: {total}% {splitNeeded && '(must be 100%)'}
          {!enabled && total !== 100 && '(the saved split is kept while round-ups are off)'}
        </p>
      </fieldset>
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
      {saved && (
        <p className="success" role="status">
          Saved.
        </p>
      )}
      <button type="submit" disabled={busy || splitNeeded}>
        {busy ? 'Saving…' : 'Save'}
      </button>
    </form>
  );
}

// The API's reason codes (ADR-I006) in words; an unknown code is shown as it is.
const reasons: Record<string, string> = {
  NO_EUR_ACCOUNT: 'no active EUR account',
  INSUFFICIENT_FUNDS: 'not enough money',
  ACCOUNT_NOT_ACTIVE: 'account not active',
  PRICE_UNAVAILABLE: 'price unavailable',
  DEBIT_FAILED: 'the charge failed',
  INVESTING_FAILED: 'charged, but investing failed',
};

const statuses: Record<RoundUpView['status'], string> = {
  Pending: 'Processing',
  Charged: 'Processing',
  Completed: 'Invested',
  Skipped: 'Skipped',
  Failed: 'Failed',
};

function History({ roundUps }: { roundUps: RoundUpView[] }) {
  if (roundUps.length === 0) {
    return <p className="muted">No round-ups yet. They appear after card payments while round-ups are on.</p>;
  }
  return (
    <table>
      <thead>
        <tr>
          <th>Date</th>
          <th className="num">Round-up</th>
          <th className="num">Amount</th>
          <th>Status</th>
          <th>Bought</th>
        </tr>
      </thead>
      <tbody>
        {roundUps.map((r) => (
          <tr key={r.transactionId}>
            <td>{dateTime(r.createdAt)}</td>
            <td className="num">{money(r.roundedAmountEur, 'EUR')}</td>
            <td className="num">{money(r.amountEur, 'EUR')}</td>
            <td>
              {statuses[r.status]}
              {r.reasonCode && <span className="muted">: {reasons[r.reasonCode] ?? r.reasonCode}</span>}
            </td>
            <td>
              {r.orders.map((o) => (
                <div key={o.asset}>
                  {money(o.amountEur, 'EUR')} → {units(o.units)} {o.asset}
                </div>
              ))}
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

// SCR-24 "Export Tax CSV Statement": all buys and sales of the chosen year as a file (ADR-I011).
function StatementExport() {
  const thisYear = new Date().getFullYear();
  const [year, setYear] = useState(thisYear);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();

  async function download() {
    setBusy(true);
    setError(undefined);
    try {
      const { blob, fileName } = await downloadStatement(year);
      const url = URL.createObjectURL(blob);
      const link = document.createElement('a');
      link.href = url;
      link.download = fileName;
      link.click();
      URL.revokeObjectURL(url);
    } catch (e) {
      setError(errorMessage(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="statement">
      <label>
        Tax year{' '}
        <select value={year} onChange={(e) => setYear(Number(e.target.value))}>
          {[thisYear, thisYear - 1, thisYear - 2].map((y) => (
            <option key={y} value={y}>
              {y}
            </option>
          ))}
        </select>
      </label>{' '}
      <button type="button" className="secondary" disabled={busy} onClick={download}>
        Export tax CSV statement
      </button>
      <p className="muted">Every buy and sale of the year, with dates in UTC, for your tax return.</p>
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
    </div>
  );
}
