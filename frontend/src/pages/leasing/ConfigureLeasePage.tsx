import { useState, type FormEvent } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import { getAccounts } from '../../api/endpoints';
import { ApiError } from '../../api/client';
import { createLease, getVehicles, type BaseInsurance, type Vehicle } from '../../api/leasing';
import type { AccountView } from '../../api/types';
import { useLoad } from '../../api/useLoad';
import { Section } from '../../components/Section';
import { TextField } from '../../components/TextField';
import { iban, money } from '../../format';
import { CarGallery } from './CarGallery';
import { km, KmOptions, leasingError, parseDownPayment, payingAccounts, TermOptions } from './leasingFormat';

type Fields = Record<string, string[]>;

// SCR-12: the builder wizard. "Build and review" sends the configuration to the API, whose LeasingContractBuilder
// validates it and prices it; the quote (SCR-13) is the new contract's own page (ADR-L008).
export function ConfigureLeasePage() {
  const [params] = useSearchParams();
  const vehicleId = params.get('vehicle') ?? '';
  const vehicles = useLoad(getVehicles);
  const accounts = useLoad(getAccounts);

  return (
    <div className="leasing">
      <Link className="back-link" to="/leasing/catalog">
        Back to the catalog
      </Link>
      <h1>Configure your lease</h1>
      <p className="page-intro">Pick the term, the mileage and the insurance. You see the monthly fee before you agree to anything.</p>
      <Section error={vehicles.error} loaded={vehicles.data}>
        {(list) => {
          const vehicle = list.find((v) => v.id === vehicleId);
          if (!vehicle) {
            return <p className="warning">This car isn't in the catalog. Choose one from the catalog.</p>;
          }
          if (vehicle.stock <= 0) {
            return <p className="warning">The {vehicle.model} is not in stock right now. Choose another car from the catalog.</p>;
          }
          return <LeaseForm vehicle={vehicle} accounts={accounts.data} accountsError={accounts.error} />;
        }}
      </Section>
    </div>
  );
}

function LeaseForm({ vehicle, accounts, accountsError }: { vehicle: Vehicle; accounts?: AccountView[]; accountsError?: string }) {
  const navigate = useNavigate();
  const [termMonths, setTermMonths] = useState(36);
  const [annualKm, setAnnualKm] = useState(20000);
  const [insurance, setInsurance] = useState<BaseInsurance>('FullKasko');
  const [extendedWarranty, setExtendedWarranty] = useState(false);
  const [travelCoverage, setTravelCoverage] = useState(false);
  // SCR-12 suggests 10 % of the price; the API itself has no default (ADR-L004).
  const [downPayment, setDownPayment] = useState((Math.round(vehicle.price * 10) / 100).toFixed(2));
  const [accountId, setAccountId] = useState('');
  const [fields, setFields] = useState<Fields>({});
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const eligible = payingAccounts(accounts ?? []);
  const chosenAccount = accountId || eligible[0]?.id || '';

  async function submit(event: FormEvent) {
    event.preventDefault();
    setError(null);
    const down = parseDownPayment(downPayment);
    if (down === null) {
      setFields({ downPayment: ['Enter an amount of 0 or more with at most 2 decimals, e.g. 5620.00.'] });
      return;
    }
    setFields({});
    setBusy(true);
    try {
      const contract = await createLease({
        vehicleId: vehicle.id,
        accountId: chosenAccount,
        termMonths,
        annualKm,
        downPayment: down,
        insurance,
        extendedWarranty,
        travelCoverage,
      });
      navigate(`/leasing/${contract.id}`);
    } catch (e) {
      if (e instanceof ApiError && Object.keys(e.fields).length > 0) {
        setFields(e.fields);
        setError('Please correct the marked fields.');
      } else {
        setError(leasingError(e));
      }
    } finally {
      setBusy(false);
    }
  }

  return (
    <form className="card lease-form" aria-label="Configure the lease" onSubmit={submit} noValidate>
      <h2>{vehicle.model}</h2>
      <CarGallery model={vehicle.model} stock={vehicle.stock} />
      <p className="muted">
        VIN {vehicle.vin} | {money(vehicle.price, 'EUR')} | {vehicle.dealerName}
      </p>

      <fieldset>
        <legend>Duration</legend>
        <div className="inline">
          {TermOptions.map((t) => (
            <label key={t}>
              <input type="radio" name="term" checked={termMonths === t} onChange={() => setTermMonths(t)} /> {t} months
            </label>
          ))}
        </div>
        <FieldError messages={fields.termMonths} />
      </fieldset>

      <fieldset>
        <legend>Kilometres a year</legend>
        <div className="inline">
          {KmOptions.map((k) => (
            <label key={k}>
              <input type="radio" name="km" checked={annualKm === k} onChange={() => setAnnualKm(k)} /> {km(k)}
            </label>
          ))}
        </div>
        <FieldError messages={fields.annualKm} />
      </fieldset>

      <fieldset>
        <legend>Insurance (required)</legend>
        <div className="inline">
          <label>
            <input type="radio" name="insurance" checked={insurance === 'FullKasko'} onChange={() => setInsurance('FullKasko')} /> Full Kasko
          </label>
          <label>
            <input type="radio" name="insurance" checked={insurance === 'Franchise'} onChange={() => setInsurance('Franchise')} /> Franchise
          </label>
        </div>
        <FieldError messages={fields.insurance} />
      </fieldset>

      <fieldset>
        <legend>Optional add-ons</legend>
        <label className="checkbox">
          <input type="checkbox" checked={extendedWarranty} onChange={(e) => setExtendedWarranty(e.target.checked)} />
          <span>Extended warranty</span>
        </label>
        <label className="checkbox">
          <input type="checkbox" checked={travelCoverage} onChange={(e) => setTravelCoverage(e.target.checked)} />
          <span>Travel coverage</span>
        </label>
      </fieldset>

      <TextField
        label="Down payment (EUR)"
        inputMode="decimal"
        value={downPayment}
        onChange={setDownPayment}
        errors={fields.downPayment}
        hint="10% of the price is suggested; 0 is allowed. A larger down payment lowers the monthly fee."
      />

      <label>
        Pay from account
        <select value={chosenAccount} onChange={(e) => setAccountId(e.target.value)}>
          {eligible.map((a) => (
            <option key={a.id} value={a.id}>
              {iban(a.iban)} – {money(a.availableBalance, a.currency)}
            </option>
          ))}
        </select>
      </label>
      {accounts && eligible.length === 0 && <p className="warning">You need an active EUR account of your own first.</p>}
      {accountsError && <p className="error">{accountsError}</p>}
      <FieldError messages={fields.accountId ?? fields.customer} />
      <FieldError messages={fields.vehicleId} />

      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
      <div className="controls">
        <button type="submit" disabled={busy || !chosenAccount}>
          {busy ? 'Building…' : 'Build and review the quote'}
        </button>
        <Link to="/leasing/catalog">Cancel</Link>
      </div>
      <p className="muted">Nothing is signed or paid yet. The next step shows the monthly fee before you accept.</p>
    </form>
  );
}

function FieldError({ messages }: { messages?: string[] }) {
  return messages && messages.length > 0 ? <span className="field-error">{messages.join(' ')}</span> : null;
}
