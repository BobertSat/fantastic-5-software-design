import { useState, type FormEvent } from 'react';
import { ApiError, errorMessage } from '../../api/client';
import { decideRate, quoteMortgage, signMortgage, type MortgageDetails, type RateType } from '../../api/mortgages';
import { useLoad } from '../../api/useLoad';
import { Section } from '../../components/Section';
import { money } from '../../format';
import { rate, term } from './mortgageFormat';

/** SCR-08: fixed vs variable for this loan, side by side (Strategy pattern, ADR-M004/M008). Re-choosing is allowed. */
export function RateChoice({ mortgage, onChosen }: { mortgage: MortgageDetails; onChosen: () => void }) {
  const quote = useLoad(() => quoteMortgage(mortgage.amount, mortgage.termMonths));
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  async function choose(rateType: RateType) {
    setError(null);
    setBusy(true);
    try {
      await decideRate(mortgage.id, rateType);
      onChosen();
    } catch (e) {
      setError(errorMessage(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <section className="card" aria-labelledby="rate-title">
      <h2 id="rate-title">Choose your interest rate</h2>
      <Section error={quote.error} loaded={quote.data}>
        {(q) => (
          <div className="options">
            {q.options.map((o) => {
              const chosen = mortgage.rateType === o.rateType;
              return (
                <div key={o.rateType} className={`option${chosen ? ' selected' : ''}`} aria-label={`${o.rateType} rate`} role="group">
                  <h3>{o.rateType === 'Fixed' ? 'Fixed' : 'Variable'}</h3>
                  <p className="amount">{money(o.monthlyPayment, 'EUR')} a month</p>
                  <p>
                    {rate(o.annualRate)}
                    {o.euribor !== null && o.margin !== null && (
                      <span className="muted">
                        {' '}
                        = Euribor {rate(o.euribor)} + {rate(o.margin)}
                      </span>
                    )}
                  </p>
                  <p className="muted">
                    {o.rateType === 'Fixed'
                      ? 'The same payment for the whole term.'
                      : 'Follows Euribor: the payment changes when Euribor does.'}
                  </p>
                  <p className="muted">
                    Total interest {money(o.totalInterest, 'EUR')}, total {money(o.totalCost, 'EUR')}
                  </p>
                  {chosen ? (
                    <p className="success">Chosen</p>
                  ) : (
                    <button type="button" disabled={busy} onClick={() => choose(o.rateType)}>
                      Choose {o.rateType === 'Fixed' ? 'fixed' : 'variable'}
                    </button>
                  )}
                </div>
              );
            })}
          </div>
        )}
      </Section>
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
    </section>
  );
}

/** SCR-09: sign with the authenticator code (ADR-M013); the loan is paid into the account at once (ADR-M016). */
export function SignContract({ mortgage, onSigned }: { mortgage: MortgageDetails; onSigned: () => void }) {
  const [code, setCode] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setError(null);
    setBusy(true);
    try {
      await signMortgage(mortgage.id, code);
      onSigned();
    } catch (e) {
      setError(e instanceof ApiError && e.code === 'SCA_FAILED' ? 'That code is not valid. Enter the current code from your authenticator app.' : errorMessage(e));
      setCode('');
    } finally {
      setBusy(false);
    }
  }

  return (
    <form className="card" aria-label="Sign the contract" onSubmit={submit}>
      <h2>Sign the contract</h2>
      <p>
        {money(mortgage.amount, 'EUR')} over {term(mortgage.termMonths)} at {rate(mortgage.annualRate ?? 0)} (
        {mortgage.rateType === 'Fixed' ? 'fixed' : 'variable'}): <strong>{money(mortgage.monthlyPayment ?? 0, 'EUR')}</strong> a month,
        the first payment one month after signing.
      </p>
      {mortgage.rateType === 'Variable' && (
        <p className="muted">A variable rate is set at today's Euribor when you sign, so the payment can differ slightly from the quote.</p>
      )}
      <p className="muted">The loan is paid into your account as soon as you sign.</p>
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
        {busy ? 'Signing…' : 'Sign and receive the loan'}
      </button>
    </form>
  );
}
