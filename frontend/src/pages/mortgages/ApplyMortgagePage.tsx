import { useEffect, useState, type FormEvent } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { ApiError, errorMessage } from '../../api/client';
import { applyForMortgage, getMyAccounts, quoteMortgage, type MortgagePurpose, type MortgageQuote } from '../../api/mortgages';
import { useLoad } from '../../api/useLoad';
import { TextField } from '../../components/TextField';
import { iban, money } from '../../format';
import { parseAmount, ratio, term } from './mortgageFormat';

// Limits shown to the customer; the API checks them (ADR-M005, ADR-M020).
const MaxDti = 0.35;
const MaxLtv = 0.85;
const TermYears = [5, 10, 15, 20, 25, 30];
const QuoteDelayMs = 300;

type Fields = Record<string, string[]>;

// An amount the browser can't read would be sent as null, which the API rejects without naming the field,
// so these are checked here first (e.g. a browser autofill put a phone number or "LT" in them).
function checkAmounts(amounts: { propertyValue: number; downPayment: number; netMonthlyIncome: number; existingMonthlyDebt: number }): Fields {
  const fields: Fields = {};
  if (!(amounts.propertyValue > 0)) {
    fields.propertyValue = ['Enter the price in euros, e.g. 150000.'];
  }
  if (!(amounts.downPayment >= 0)) {
    fields.downPayment = ['Enter the down payment in euros, e.g. 30000.'];
  }
  if (!(amounts.netMonthlyIncome > 0)) {
    fields.netMonthlyIncome = ['Enter your monthly income in euros, e.g. 2500.'];
  }
  if (!(amounts.existingMonthlyDebt >= 0)) {
    fields.existingMonthlyDebt = ['Enter 0 or more.'];
  }
  return fields;
}

// SCR-06: the application form, with a live estimate of the installment, DTI and LTV from the quote endpoint.
// Submitting scores the application at once (ADR-M006); the result (SCR-07 / SCR-07B) is the mortgage's own page.
export function ApplyMortgagePage() {
  const navigate = useNavigate();
  const accounts = useLoad(getMyAccounts);
  const [propertyValue, setPropertyValue] = useState('');
  const [downPayment, setDownPayment] = useState('');
  const [years, setYears] = useState('25');
  const [purpose, setPurpose] = useState<MortgagePurpose>('Primary');
  const [income, setIncome] = useState('');
  const [debt, setDebt] = useState('0');
  const [accountId, setAccountId] = useState('');
  const [documentRef, setDocumentRef] = useState('');
  const [consent, setConsent] = useState(false);
  const [fields, setFields] = useState<Fields>({});
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const eurAccounts = (accounts.data ?? []).filter((a) => a.currency === 'EUR' && a.status === 'Active');
  const chosenAccount = accountId || eurAccounts[0]?.id || '';
  const value = parseAmount(propertyValue);
  const down = parseAmount(downPayment);
  const amount = value > 0 && down >= 0 && value > down ? value - down : null;
  const months = Number(years) * 12;
  const quote = useQuote(amount, months);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setError(null);
    const invalid = checkAmounts({ propertyValue: value, downPayment: down, netMonthlyIncome: parseAmount(income), existingMonthlyDebt: parseAmount(debt) });
    if (Object.keys(invalid).length > 0) {
      setFields(invalid);
      setError('Please correct the marked fields.');
      return;
    }
    setFields({});
    setBusy(true);
    try {
      const mortgage = await applyForMortgage({
        propertyValue: value,
        downPayment: down,
        amount: amount ?? 0,
        termMonths: months,
        purpose,
        netMonthlyIncome: parseAmount(income),
        existingMonthlyDebt: parseAmount(debt),
        accountId: chosenAccount,
        incomeProofDocumentRef: documentRef.trim(),
        creditCheckConsent: consent,
      });
      navigate(`/mortgages/${mortgage.id}`);
    } catch (e) {
      if (e instanceof ApiError && Object.keys(e.fields).length > 0) {
        setFields(e.fields);
        setError('Please correct the marked fields.');
      } else {
        setError(e instanceof ApiError && e.code === 'KYC_NOT_VERIFIED' ? 'Finish verifying your identity (2FA setup) before applying.' : errorMessage(e));
      }
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="apply">
      <Link className="back-link" to="/mortgages">
        Back to my mortgages
      </Link>
      <h1>Apply for a mortgage</h1>
      <p className="page-intro">Tell us about the home and your income. You see the decision and the rates before you sign anything.</p>
      <form onSubmit={submit} aria-label="Mortgage application" className="card" noValidate>
        <h2>The property and the loan</h2>
        <TextField label="Property price (EUR)" inputMode="decimal" autoComplete="off" value={propertyValue} onChange={setPropertyValue} errors={fields.propertyValue} />
        <TextField
          label="Down payment (EUR)"
          inputMode="decimal"
          autoComplete="off"
          value={downPayment}
          onChange={setDownPayment}
          errors={fields.downPayment}
          hint="At least 15% of the price."
        />
        <p aria-live="polite">
          Loan: <strong>{amount === null ? '—' : money(amount, 'EUR')}</strong>
          {fields.amount && <span className="field-error">{fields.amount.join(' ')}</span>}
        </p>
        <label>
          Term
          <select value={years} onChange={(e) => setYears(e.target.value)}>
            {TermYears.map((y) => (
              <option key={y} value={y}>
                {term(y * 12)} ({y * 12} months)
              </option>
            ))}
          </select>
        </label>
        {fields.termMonths && <span className="field-error">{fields.termMonths.join(' ')}</span>}
        <fieldset>
          <legend>Purpose</legend>
          <div className="inline">
            <label>
              <input type="radio" name="purpose" checked={purpose === 'Primary'} onChange={() => setPurpose('Primary')} /> Home to live in
            </label>
            <label>
              <input type="radio" name="purpose" checked={purpose === 'BuyToLet'} onChange={() => setPurpose('BuyToLet')} /> Buy to let
            </label>
          </div>
        </fieldset>

        <h2>Your finances</h2>
        <TextField label="Net monthly income (EUR)" inputMode="decimal" autoComplete="off" value={income} onChange={setIncome} errors={fields.netMonthlyIncome} />
        <TextField
          label="Other loan payments per month (EUR)"
          inputMode="decimal"
          autoComplete="off"
          value={debt}
          onChange={setDebt}
          errors={fields.existingMonthlyDebt}
          hint="Car loans, leasing, credit cards. 0 if none."
        />
        <TextField
          label="Proof of income (document reference)"
          autoComplete="off"
          value={documentRef}
          onChange={setDocumentRef}
          errors={fields.incomeProofDocumentRef}
          hint="For example the name of the uploaded bank statement."
        />
        <label>
          Account for the payout and the monthly payments
          <select value={chosenAccount} onChange={(e) => setAccountId(e.target.value)}>
            {eurAccounts.map((a) => (
              <option key={a.id} value={a.id}>
                {iban(a.iban)} – {money(a.availableBalance, a.currency)}
              </option>
            ))}
          </select>
        </label>
        {accounts.data && eurAccounts.length === 0 && <p className="warning">You need an active EUR account first.</p>}
        {accounts.error && <p className="error">{accounts.error}</p>}
        {fields.accountId && <span className="field-error">{fields.accountId.join(' ')}</span>}

        <Estimate quote={quote} amount={amount} propertyValue={value} income={parseAmount(income)} debt={parseAmount(debt)} />

        <label className="checkbox">
          <input type="checkbox" checked={consent} onChange={(e) => setConsent(e.target.checked)} />
          <span>I agree to an automated credit check with the credit bureau.</span>
        </label>
        {fields.creditCheckConsent && <span className="field-error">{fields.creditCheckConsent.join(' ')}</span>}

        {error && (
          <p className="error" role="alert">
            {error}
          </p>
        )}
        <button type="submit" disabled={busy}>
          {busy ? 'Checking…' : 'Apply'}
        </button>
        <p className="muted">You get the decision right away. Nothing is signed or paid until you sign the contract.</p>
      </form>
    </div>
  );
}

/** The quote for the current loan and term, fetched a moment after the customer stops typing. */
function useQuote(amount: number | null, months: number) {
  const [state, setState] = useState<{ quote?: MortgageQuote; error?: string }>({});

  useEffect(() => {
    if (amount === null) {
      setState({});
      return;
    }
    let active = true;
    const timer = setTimeout(() => {
      quoteMortgage(amount, months)
        .then((quote) => active && setState({ quote }))
        .catch((e: unknown) => active && setState({ error: errorMessage(e) }));
    }, QuoteDelayMs);
    return () => {
      active = false;
      clearTimeout(timer);
    };
  }, [amount, months]);

  return state;
}

function Estimate({
  quote,
  amount,
  propertyValue,
  income,
  debt,
}: {
  quote: { quote?: MortgageQuote; error?: string };
  amount: number | null;
  propertyValue: number;
  income: number;
  debt: number;
}) {
  if (amount === null) {
    return <p className="muted">Enter the price and the down payment to see your monthly payment.</p>;
  }
  if (quote.error) {
    return <p className="warning">{quote.error}</p>;
  }
  if (!quote.quote) {
    return <p className="muted">Calculating…</p>;
  }
  // The DTI uses the higher of the two installments (ADR-M005), like the scoring will.
  const highest = Math.max(...quote.quote.options.map((o) => o.monthlyPayment));
  const ltv = amount / propertyValue;
  const dti = income > 0 ? ((Number.isNaN(debt) ? 0 : debt) + highest) / income : null;
  return (
    <section className="estimate" aria-label="Estimate">
      <h2>Estimate</h2>
      <ul>
        {quote.quote.options.map((o) => (
          <li key={o.rateType}>
            {o.rateType === 'Fixed' ? 'Fixed' : 'Variable'}: <strong>{money(o.monthlyPayment, 'EUR')}</strong> a month
          </li>
        ))}
      </ul>
      <p>
        Loan-to-value: <span className={ltv <= MaxLtv ? 'gain' : 'loss'}>{ratio(ltv)}</span> <span className="muted">(at most {ratio(MaxLtv)})</span>
        <br />
        Debt-to-income:{' '}
        {dti === null ? (
          <span className="muted">enter your income</span>
        ) : (
          <>
            <span className={dti <= MaxDti ? 'gain' : 'loss'}>{ratio(dti)}</span> <span className="muted">(at most {ratio(MaxDti)})</span>
          </>
        )}
      </p>
    </section>
  );
}
