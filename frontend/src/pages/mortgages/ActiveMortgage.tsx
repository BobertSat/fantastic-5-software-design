import { useState, type FormEvent } from 'react';
import { ApiError, errorMessage } from '../../api/client';
import {
  getSchedule,
  payDue,
  previewEarlyRepayment,
  repayEarly,
  type EarlyRepaymentMode,
  type EarlyRepaymentOption,
  type EarlyRepaymentPreview,
  type InstallmentView,
  type MortgageDetails,
} from '../../api/mortgages';
import { useLoad } from '../../api/useLoad';
import { Section } from '../../components/Section';
import { money } from '../../format';
import { day, parseAmount, rate, term } from './mortgageFormat';

const FirstRows = 12;

/** SCR-10: the running mortgage: balance, overdue payments, early repayment and the schedule. */
export function ActiveMortgage({ mortgage, onChanged }: { mortgage: MortgageDetails; onChanged: () => void }) {
  const schedule = useLoad(() => getSchedule(mortgage.id));

  function changed() {
    onChanged();
    schedule.reload();
  }

  return (
    <>
      <section className="card" aria-labelledby="summary-title">
        <h2 id="summary-title">Your mortgage</h2>
        <div className="totals">
          <div className="total">
            <span className="amount">{money(mortgage.remainingPrincipal, 'EUR')}</span>
            <span className="muted">still to repay of {money(mortgage.amount, 'EUR')}</span>
          </div>
          {mortgage.monthlyPayment !== null && mortgage.state !== 'Closed' && (
            <div className="total">
              <span className="amount">{money(mortgage.monthlyPayment, 'EUR')}</span>
              <span className="muted">a month{mortgage.nextDueDate && `, next on ${day(mortgage.nextDueDate)}`}</span>
            </div>
          )}
          <div className="total">
            <span className="amount">{rate(mortgage.annualRate ?? 0)}</span>
            <span className="muted">
              {mortgage.rateType === 'Variable' ? 'variable, follows Euribor' : 'fixed for the whole term'}
            </span>
          </div>
        </div>
        {mortgage.state !== 'Closed' && <p className="muted">{term(mortgage.remainingTermMonths)} of payments left.</p>}
        {mortgage.state === 'Closed' && (
          <p className={mortgage.closureReason === 'Repaid' ? 'success' : 'warning'}>
            {mortgage.closureReason === 'Repaid'
              ? 'Fully repaid. Congratulations!'
              : 'The contract was terminated because payments stayed overdue for more than 90 days.'}
          </p>
        )}
      </section>

      {mortgage.state === 'Delinquent' && <Overdue mortgage={mortgage} onPaid={changed} />}
      {mortgage.state === 'Active' && <EarlyRepayment mortgage={mortgage} onRepaid={changed} />}

      <section className="card" aria-labelledby="schedule-title">
        <h2 id="schedule-title">Repayment schedule</h2>
        <Section error={schedule.error} loaded={schedule.data}>
          {(rows) => <Schedule rows={rows} />}
        </Section>
      </section>
    </>
  );
}

/** Delinquent (ADR-M009): what is overdue and one button to pay it all; no code needed (ADR-M013). */
function Overdue({ mortgage, onPaid }: { mortgage: MortgageDetails; onPaid: () => void }) {
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  async function pay() {
    setError(null);
    setBusy(true);
    try {
      await payDue(mortgage.id);
      onPaid();
    } catch (e) {
      setError(
        e instanceof ApiError && e.code === 'INSUFFICIENT_FUNDS'
          ? 'Your account does not have enough money for the overdue payments. Add money and try again.'
          : errorMessage(e),
      );
    } finally {
      setBusy(false);
    }
  }

  return (
    <section className="card overdue" aria-labelledby="overdue-title">
      <h2 id="overdue-title">Payment overdue</h2>
      <p>
        A payment has been overdue since {mortgage.delinquentSince ? day(mortgage.delinquentSince) : 'its due date'}. Pay everything that is due
        to bring the mortgage back to normal. After 90 days the bank may terminate the contract.
      </p>
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
      <button type="button" disabled={busy} onClick={pay}>
        {busy ? 'Paying…' : 'Pay overdue amount'}
      </button>
    </section>
  );
}

/** Early repayment (ADR-M021): enter an amount, compare the two options, confirm one with the authenticator code. */
function EarlyRepayment({ mortgage, onRepaid }: { mortgage: MortgageDetails; onRepaid: () => void }) {
  const [amount, setAmount] = useState('');
  const [preview, setPreview] = useState<EarlyRepaymentPreview | null>(null);
  const [mode, setMode] = useState<EarlyRepaymentMode>('ReduceTerm');
  const [code, setCode] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [done, setDone] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  async function showOptions(event: FormEvent) {
    event.preventDefault();
    setError(null);
    setDone(null);
    setPreview(null);
    const value = parseAmount(amount);
    if (!(value > 0)) {
      setError('Enter an amount greater than 0.');
      return;
    }
    setBusy(true);
    try {
      setPreview(await previewEarlyRepayment(mortgage.id, value));
      setMode('ReduceTerm');
    } catch (e) {
      setError(errorMessage(e));
    } finally {
      setBusy(false);
    }
  }

  async function confirm(event: FormEvent) {
    event.preventDefault();
    if (!preview) {
      return;
    }
    setError(null);
    setBusy(true);
    try {
      const result = await repayEarly(mortgage.id, preview.amount, mode, code);
      setDone(
        result.state === 'Closed'
          ? `Repaid ${money(result.amount, 'EUR')}: the mortgage is fully repaid.`
          : `Repaid ${money(result.amount, 'EUR')}. New payment ${money(result.monthlyPayment, 'EUR')}, ${term(result.remainingTermMonths)} left; you save ${money(result.interestSaved, 'EUR')} in interest.`,
      );
      setPreview(null);
      setAmount('');
      onRepaid();
    } catch (e) {
      setError(e instanceof ApiError && e.code === 'SCA_FAILED' ? 'That code is not valid. Enter the current code from your authenticator app.' : errorMessage(e));
    } finally {
      setCode('');
      setBusy(false);
    }
  }

  return (
    <section className="card" aria-labelledby="early-title">
      <h2 id="early-title">Repay early</h2>
      <form onSubmit={showOptions} aria-label="Early repayment amount" className="inline-form">
        <label>
          Amount in EUR
          <input inputMode="decimal" value={amount} onChange={(e) => setAmount(e.target.value)} placeholder={`up to ${money(mortgage.remainingPrincipal, 'EUR')}`} />
        </label>
        <button type="submit" className="secondary" disabled={busy}>
          Show options
        </button>
      </form>
      <p className="muted">No fee: the whole amount reduces what you owe.</p>

      {preview && (
        <form className="reveal" onSubmit={confirm} aria-label="Confirm early repayment">
          {preview.fullRepayment ? (
            <p>
              This repays the whole mortgage and saves {money(preview.reduceTerm.interestSaved, 'EUR')} in interest.
            </p>
          ) : (
            <div className="options">
              <Option option={preview.reduceTerm} selected={mode === 'ReduceTerm'} onSelect={setMode} title="Finish sooner" />
              {preview.reducePayment ? (
                <Option option={preview.reducePayment} selected={mode === 'ReducePayment'} onSelect={setMode} title="Pay less each month" />
              ) : (
                <p className="muted">What would be left is too small to spread over the remaining months, so only finishing sooner is possible.</p>
              )}
            </div>
          )}
          <p className="muted">
            Now: {money(preview.currentMonthlyPayment, 'EUR')} a month for {term(preview.currentRemainingTermMonths)}.
          </p>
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
          <button type="submit" disabled={busy || code.length !== 6}>
            {busy ? 'Repaying…' : `Repay ${money(preview.amount, 'EUR')}`}
          </button>
        </form>
      )}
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
    </section>
  );
}

function Option({
  option,
  selected,
  onSelect,
  title,
}: {
  option: EarlyRepaymentOption;
  selected: boolean;
  onSelect: (mode: EarlyRepaymentMode) => void;
  title: string;
}) {
  return (
    <label className={`option${selected ? ' selected' : ''}`}>
      <span className="option-title">
        <input type="radio" name="mode" checked={selected} onChange={() => onSelect(option.mode)} /> {title}
      </span>
      <span>
        {money(option.newMonthlyPayment, 'EUR')} a month for {term(option.newRemainingTermMonths)}
        {option.newLastDueDate && `, last payment ${day(option.newLastDueDate)}`}
      </span>
      <span className="gain">You save {money(option.interestSaved, 'EUR')} in interest</span>
    </label>
  );
}

const statusLabels = { Scheduled: 'Scheduled', Paid: 'Paid', Overdue: 'Overdue' } as const;

function Schedule({ rows }: { rows: InstallmentView[] }) {
  const [all, setAll] = useState(false);
  if (rows.length === 0) {
    return <p className="muted">No payments left.</p>;
  }
  const shown = all ? rows : rows.slice(0, FirstRows);
  return (
    <>
      <table aria-label="Installments">
        <thead>
          <tr>
            <th className="num">#</th>
            <th>Due</th>
            <th className="num">Principal</th>
            <th className="num">Interest</th>
            <th className="num">Payment</th>
            <th>Status</th>
          </tr>
        </thead>
        <tbody>
          {shown.map((r) => (
            <tr key={r.seq} className={r.status === 'Overdue' ? 'overdue-row' : undefined}>
              <td className="num">{r.seq}</td>
              <td>{day(r.dueDate)}</td>
              <td className="num">{money(r.principalPart, 'EUR')}</td>
              <td className="num">{money(r.interestPart, 'EUR')}</td>
              <td className="num">{money(r.amount, 'EUR')}</td>
              <td className={r.status === 'Overdue' ? 'loss' : r.status === 'Paid' ? 'gain' : undefined}>{statusLabels[r.status]}</td>
            </tr>
          ))}
        </tbody>
      </table>
      {rows.length > FirstRows && (
        <button type="button" className="link" onClick={() => setAll(!all)}>
          {all ? 'Show fewer' : `Show all ${rows.length} payments`}
        </button>
      )}
    </>
  );
}
