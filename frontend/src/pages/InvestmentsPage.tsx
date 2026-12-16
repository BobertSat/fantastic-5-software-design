import { useState, type FormEvent } from 'react';
import { Link } from 'react-router-dom';
import { ApiError, errorMessage } from '../api/client';
import { buyInvestment, getAccounts, getAssets, getOrders, getPerformance, getPortfolio, sellInvestment } from '../api/endpoints';
import type { AccountView, AssetView, HoldingView, OrderView, PortfolioView } from '../api/types';
import { useLoad } from '../api/useLoad';
import { HistoryChart } from '../components/HistoryChart';
import { Section } from '../components/Section';
import { dateTime, iban, invalidAmount, money, parseAmount, percent, units } from '../format';

// SCR-23: the portfolio, its history, buying ("Invest", ADR-I008), selling (ADR-I010) and the latest orders.
export function InvestmentsPage() {
  const portfolio = useLoad(getPortfolio);
  const performance = useLoad(() => getPerformance(30));
  const orders = useLoad(() => getOrders(10));
  const assets = useLoad(getAssets);
  const accounts = useLoad(getAccounts);
  // If the accounts can't be loaded, the forms still work: the API then uses the first EUR account.
  const payable = investableAccounts(accounts.data ?? []);

  function traded() {
    portfolio.reload();
    orders.reload();
    accounts.reload();
  }

  return (
    <div className="investments">
      <h1>Investments</h1>
      <p className="page-intro">Buy and sell crypto and ETFs, and see what your portfolio is worth today.</p>
      <p>
        {/* SCR-23 [Adjust Allocation]: the round-up split lives with the other round-up settings. */}
        <Link className="action-link" to="/investments/round-ups">Adjust allocation and round-ups</Link>
      </p>

      <section className="card" aria-labelledby="portfolio-title">
        <h2 id="portfolio-title">Portfolio</h2>
        <Section error={portfolio.error} loaded={portfolio.data}>
          {(p) => <Portfolio portfolio={p} />}
        </Section>
      </section>

      <section className="card" aria-labelledby="history-title">
        <h2 id="history-title">Last 30 days</h2>
        <Section error={performance.error} loaded={performance.data}>
          {(p) => (
            <>
              <p>
                Market gain:{' '}
                <span className={p.gainEur >= 0 ? 'gain' : 'loss'}>
                  {money(p.gainEur, 'EUR')} ({percent(p.gainPercent)})
                </span>
              </p>
              <HistoryChart points={p.points} />
            </>
          )}
        </Section>
      </section>

      <section className="card" aria-labelledby="invest-title">
        <h2 id="invest-title">Invest</h2>
        <Section error={assets.error} loaded={assets.data}>
          {(a) => <BuyForm assets={a} accounts={payable} onBought={traded} />}
        </Section>
      </section>

      <section className="card" aria-labelledby="sell-title">
        <h2 id="sell-title">Sell</h2>
        <Section error={portfolio.error} loaded={portfolio.data}>
          {(p) => <SellForm holdings={p.holdings} accounts={payable} onSold={traded} />}
        </Section>
      </section>

      <section className="card" aria-labelledby="orders-title">
        <h2 id="orders-title">Latest orders</h2>
        <Section error={orders.error} loaded={orders.data}>
          {(o) => <Orders orders={o} />}
        </Section>
      </section>
    </div>
  );
}

function Portfolio({ portfolio }: { portfolio: PortfolioView }) {
  if (portfolio.holdings.length === 0) {
    return <p className="muted">Nothing invested yet. Buy below, or turn on card round-ups.</p>;
  }
  return (
    <>
      <div className="totals">
        <div className="total">
          <span className="amount">{money(portfolio.valueEur, 'EUR')}</span>
          <span className="muted">put in {money(portfolio.investedEur, 'EUR')}</span>
        </div>
        <div className="total">
          <span className={`amount ${portfolio.profitEur >= 0 ? 'gain' : 'loss'}`}>
            {money(portfolio.profitEur, 'EUR')} ({percent(portfolio.profitPercent)})
          </span>
          <span className="muted">profit</span>
        </div>
        <div className="total">
          <span className="amount">{money(portfolio.roundUpsInvestedEur, 'EUR')}</span>
          <span className="muted">cumulative round-ups</span>
        </div>
      </div>
      {!portfolio.pricesComplete && <p className="warning">Some prices are missing, so the value may be incomplete.</p>}
      <table>
        <thead>
          <tr>
            <th>Asset</th>
            <th className="num">Units</th>
            <th className="num">Put in</th>
            <th className="num">Value</th>
            <th className="num">Profit</th>
            <th className="num">Share</th>
          </tr>
        </thead>
        <tbody>
          {portfolio.holdings.map((h) => (
            <tr key={h.asset}>
              <td>
                {h.name} <span className="muted">{h.asset}</span>
                {h.price?.isStale && (
                  <span className="badge" title={`The live price source did not answer; this is the last known price, from ${dateTime(h.price.asOf)}.`}>
                    last known price
                  </span>
                )}
              </td>
              <td className="num">{units(h.units)}</td>
              <td className="num">{money(h.investedEur, 'EUR')}</td>
              <td className="num">{h.valueEur === null ? '—' : money(h.valueEur, 'EUR')}</td>
              <td className={`num ${(h.profitEur ?? 0) >= 0 ? 'gain' : 'loss'}`}>{h.profitPercent === null ? '—' : percent(h.profitPercent)}</td>
              <td className="num">{h.allocationPercent === null ? '—' : `${h.allocationPercent.toFixed(1)}%`}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </>
  );
}

/** The accounts the API lets you trade with (TradeSupport.IsUsable), in the API's order. */
export function investableAccounts(accounts: AccountView[]): AccountView[] {
  return accounts.filter((a) => a.currency === 'EUR' && a.type === 'Individual' && a.status === 'Active');
}

// The one with the most money to spend; on a tie the first, like the API.
function richest(accounts: AccountView[]): AccountView | undefined {
  return accounts.reduce<AccountView | undefined>((best, a) => (!best || a.availableBalance > best.availableBalance ? a : best), undefined);
}

/** Picks the account; shows nothing when there is none to choose (the API then decides). */
function AccountPicker({ label, accounts, value, onChange }: { label: string; accounts: AccountView[]; value?: string; onChange: (id: string) => void }) {
  if (accounts.length === 0) {
    return null;
  }

  return (
    <label>
      {label}
      <select value={value} onChange={(e) => onChange(e.target.value)}>
        {accounts.map((a) => (
          <option key={a.id} value={a.id}>
            {iban(a.iban)} – {money(a.availableBalance, 'EUR')}
          </option>
        ))}
      </select>
    </label>
  );
}

function BuyForm({ assets, accounts, onBought }: { assets: AssetView[]; accounts: AccountView[]; onBought: () => void }) {
  const buyable = assets.filter((a) => a.price !== null);
  const [asset, setAsset] = useState(buyable[0]?.symbol ?? '');
  const [accountId, setAccountId] = useState('');
  // The accounts load on their own, so the default is worked out each time until you choose.
  const account = accounts.find((a) => a.id === accountId) ?? richest(accounts);
  const [amount, setAmount] = useState('');
  const [code, setCode] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [done, setDone] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  if (buyable.length === 0) {
    return <p className="muted">Prices are unavailable right now, so buying is paused. Try again later.</p>;
  }

  async function submit(event: FormEvent) {
    event.preventDefault();
    setError(null);
    setDone(null);
    const amountEur = parseAmount(amount);
    // Checked here, so a typo doesn't use up the authenticator code.
    if (amountEur === null) {
      setError(invalidAmount);
      return;
    }
    setBusy(true);
    try {
      const order = await buyInvestment({
        asset,
        amountEur,
        totpCode: code,
        ...(account ? { accountId: account.id } : {}),
      });
      setDone(`Bought ${units(order.units)} ${order.asset} for ${money(order.amountEur, 'EUR')} at ${money(order.priceEur, 'EUR')}.`);
      setAmount('');
      setCode('');
      onBought();
    } catch (e) {
      setError(e instanceof ApiError && e.code === 'INVALID_TOTP' ? 'That code is not valid. Enter the current code from your authenticator app.' : errorMessage(e));
      // A code works only once, so always ask for a fresh one.
      setCode('');
    } finally {
      setBusy(false);
    }
  }

  return (
    <form onSubmit={submit} aria-label="Invest">
      <label>
        Asset
        <select value={asset} onChange={(e) => setAsset(e.target.value)}>
          {buyable.map((a) => (
            <option key={a.symbol} value={a.symbol}>
              {a.name} ({a.symbol}) – {money(a.price!.priceEur, 'EUR')}
            </option>
          ))}
        </select>
      </label>
      <label>
        Amount in EUR
        <input inputMode="decimal" required value={amount} onChange={(e) => setAmount(e.target.value)} placeholder="1 – 10,000" />
      </label>
      <AccountPicker label="Pay from" accounts={accounts} value={account?.id} onChange={setAccountId} />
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
      <p className="muted">Paid from your EUR account at the current price.</p>
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
      {done && (
        <p className="success" role="status">
          {done}
        </p>
      )}
      <button type="submit" disabled={busy}>
        {busy ? 'Buying…' : 'Buy'}
      </button>
    </form>
  );
}

// Units, not euros: the price may move before the sale reaches the server (ADR-I010).
// Units can have up to 10 decimals, like the API (ManualSellService.UnitDecimals); parseAmount allows only cents.
function parseUnits(text: string): number | null {
  const value = text.trim();
  if (!/^\d+([.,]\d{1,10})?$/.test(value)) {
    return null;
  }
  const units = Number(value.replace(',', '.'));
  return units > 0 ? units : null;
}

function SellForm({ holdings, accounts, onSold }: { holdings: HoldingView[]; accounts: AccountView[]; onSold: () => void }) {
  const [asset, setAsset] = useState(holdings[0]?.asset ?? '');
  const [accountId, setAccountId] = useState('');
  // Paid out to the first account unless you choose, like the API.
  const account = accounts.find((a) => a.id === accountId) ?? accounts[0];
  const [amount, setAmount] = useState('');
  const [all, setAll] = useState(false);
  const [code, setCode] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [done, setDone] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  // After selling everything of an asset it disappears from the list, so fall back to the first one.
  const holding = holdings.find((h) => h.asset === asset) ?? holdings[0];
  const selling = all ? holding?.units : parseUnits(amount);
  const price = holding?.price && !holding.price.isStale ? holding.price.priceEur : null;
  // The API rounds the payout down to whole cents.
  const estimate = price !== null && selling && selling > 0 ? Math.floor(selling * price * 100) / 100 : null;

  async function submit(event: FormEvent) {
    event.preventDefault();
    setError(null);
    setDone(null);
    if (!all && selling === null) {
      setError('Enter the units to sell as a number greater than 0, e.g. 0.0005.');
      return;
    }
    setBusy(true);
    try {
      const to = account ? { accountId: account.id } : {};
      const order = await sellInvestment(
        all
          ? { asset: holding.asset, all: true, totpCode: code, ...to }
          : { asset: holding.asset, units: selling!, totpCode: code, ...to },
      );
      setDone(`Sold ${units(order.units)} ${order.asset} for ${money(order.amountEur, 'EUR')} at ${money(order.priceEur, 'EUR')}. The money is on your EUR account.`);
      setAmount('');
      setAll(false);
      onSold();
    } catch (e) {
      setError(e instanceof ApiError && e.code === 'INVALID_TOTP' ? 'That code is not valid. Enter the current code from your authenticator app.' : errorMessage(e));
    } finally {
      // A code works only once, so always ask for a fresh one.
      setCode('');
      setBusy(false);
    }
  }

  const status = done && (
    <p className="success" role="status">
      {done}
    </p>
  );

  if (!holding) {
    return (
      <>
        {status}
        <p className="muted">Nothing to sell yet.</p>
      </>
    );
  }

  return (
    <form onSubmit={submit} aria-label="Sell">
      <label>
        Asset
        <select value={holding.asset} onChange={(e) => setAsset(e.target.value)}>
          {holdings.map((h) => (
            <option key={h.asset} value={h.asset}>
              {h.name} ({h.asset}) – you own {units(h.units)}
            </option>
          ))}
        </select>
      </label>
      <label>
        Units to sell
        <input inputMode="decimal" required={!all} disabled={all} value={all ? units(holding.units) : amount} onChange={(e) => setAmount(e.target.value)} />
      </label>
      <label className="checkbox">
        <input type="checkbox" checked={all} onChange={(e) => setAll(e.target.checked)} />
        Sell all
      </label>
      <AccountPicker label="Pay out to" accounts={accounts} value={account?.id} onChange={setAccountId} />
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
      <p className="muted">
        {estimate === null ? 'Sold at the current price; the money goes to your EUR account.' : `About ${money(estimate, 'EUR')} at the current price, paid to your EUR account.`}
      </p>
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
      {status}
      <button type="submit" disabled={busy}>
        {busy ? 'Selling…' : 'Sell'}
      </button>
    </form>
  );
}

function Orders({ orders }: { orders: OrderView[] }) {
  if (orders.length === 0) {
    return <p className="muted">No orders yet.</p>;
  }
  return (
    <table>
      <thead>
        <tr>
          <th>Date</th>
          <th>Type</th>
          <th>Asset</th>
          <th>Source</th>
          <th className="num">Amount</th>
          <th className="num">Units</th>
          <th className="num">Price</th>
        </tr>
      </thead>
      <tbody>
        {orders.map((o) => (
          <tr key={o.id}>
            <td>{dateTime(o.executedAt)}</td>
            <td>{o.side}</td>
            <td>{o.asset}</td>
            <td>{o.source === 'RoundUp' ? 'Round-up' : 'Manual'}</td>
            <td className="num">{money(o.amountEur, 'EUR')}</td>
            <td className="num">{units(o.units)}</td>
            <td className="num">{money(o.priceEur, 'EUR')}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
