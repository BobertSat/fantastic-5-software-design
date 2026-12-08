import { useState, type FormEvent } from 'react';
import { Link } from 'react-router-dom';
import { ApiError, errorMessage } from '../api/client';
import {
  cancelCard,
  changeCardLimit,
  changeCardPin,
  freezeCard,
  getAccounts,
  getAssets,
  getCards,
  getRoundUpSettings,
  issueCard,
  unfreezeCard,
} from '../api/endpoints';
import type { AccountView, AssetView, CardView, IssuedCard, RoundUpSettingsView } from '../api/types';
import { useLoad } from '../api/useLoad';
import { Section } from '../components/Section';
import { iban, money, parseAmount } from '../format';

// SCR-21 "Card Management & Security": the cards with their status and daily limit, "Freeze Card (Instant Lock)",
// "Change Card PIN via SCA" and the round-up summary. Also issuing a card (spec §9.2 POST /api/cards), changing the
// limit and cancelling, from requirement 7 "PIN management, spending limits, and temporary freeze" (ADR-S006).

// The backend's rules (CardRules), checked here first so a typo doesn't use up a 2FA code.
const maxDailyLimit = 10_000;
const defaultDailyLimit = 1_500;

export function CardsPage() {
  const cards = useLoad(getCards);
  const accounts = useLoad(getAccounts);
  const settings = useLoad(getRoundUpSettings);
  const assets = useLoad(getAssets);
  const [issued, setIssued] = useState<IssuedCard | null>(null);

  return (
    <div className="cards">
      <h1>Card management &amp; security</h1>
      <section className="card" aria-labelledby="cards-title">
        <h2 id="cards-title">My cards</h2>
        <Section error={cards.error} loaded={cards.data}>
          {(c) => <CardList cards={c} onChanged={cards.reload} />}
        </Section>
      </section>

      <section className="card" aria-labelledby="issue-title">
        <h2 id="issue-title">Issue a new card</h2>
        {issued && <IssuedNotice issued={issued} onDone={() => setIssued(null)} />}
        <Section error={accounts.error} loaded={accounts.data}>
          {(a) => (
            <IssueForm
              accounts={a}
              onIssued={(value) => {
                setIssued(value);
                cards.reload();
              }}
            />
          )}
        </Section>
      </section>

      <section className="card" aria-labelledby="round-ups-title">
        <h2 id="round-ups-title">Round-up micro-investments</h2>
        <Section
          error={settings.error ?? assets.error}
          loaded={settings.data && assets.data ? { s: settings.data, a: assets.data } : undefined}
        >
          {({ s, a }) => <RoundUpSummary settings={s} assets={a} />}
        </Section>
      </section>
    </div>
  );
}

/** "Physical debit ..5592": the last four digits, as on SCR-21. */
export function cardName(card: CardView) {
  return `${card.type} debit ..${card.maskedNumber.slice(-4)}`;
}

/** 2029-12-31 -> 12/29, as printed on a card. */
function expiry(isoDate: string) {
  const [year, month] = isoDate.split('-');
  return `${month}/${year.slice(2)}`;
}

/** Four digits, not all the same and not a straight run like 1234 or 9876 (the backend's rule). */
function pinProblem(pin: string): string | null {
  if (!/^\d{4}$/.test(pin)) {
    return 'The PIN must be exactly 4 digits.';
  }
  const steps = new Set([...pin].slice(1).map((d, i) => Number(d) - Number(pin[i])));
  if (steps.size === 1 && [0, 1, -1].includes([...steps][0])) {
    return 'Choose a PIN that is not all the same digit or a straight run like 1234.';
  }
  return null;
}

function limitProblem(text: string): string | null {
  const limit = parseAmount(text);
  if (limit === null) {
    return 'Enter the limit in euros, e.g. 1500 or 250.50.';
  }
  return limit > maxDailyLimit ? `The daily limit can be at most ${money(maxDailyLimit, 'EUR')}.` : null;
}

function CardList({ cards, onChanged }: { cards: CardView[]; onChanged: () => void }) {
  if (cards.length === 0) {
    return <p className="muted">You have no cards yet. Issue one below.</p>;
  }
  // Cancelled cards can't be used any more, so they go last and without controls.
  const open = cards.filter((c) => c.status !== 'Cancelled');
  const cancelled = cards.filter((c) => c.status === 'Cancelled');
  return (
    <>
      {open.map((card) => (
        <CardPanel key={card.id} card={card} onChanged={onChanged} />
      ))}
      {cancelled.length > 0 && (
        <>
          <h3>Cancelled cards</h3>
          <ul className="muted">
            {cancelled.map((card) => (
              <li key={card.id}>{cardName(card)}</li>
            ))}
          </ul>
        </>
      )}
    </>
  );
}

type Panel = 'none' | 'limit' | 'pin' | 'cancel';

function CardPanel({ card, onChanged }: { card: CardView; onChanged: () => void }) {
  const [panel, setPanel] = useState<Panel>('none');
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  /** True when it worked, otherwise the API's error code (or 'ERROR'), so a form can react to it. */
  async function run(action: () => Promise<unknown>, done: string): Promise<true | string> {
    setError(null);
    setNotice(null);
    setBusy(true);
    try {
      await action();
      setNotice(done);
      setPanel('none');
      onChanged();
      return true;
    } catch (e) {
      setError(errorMessage(e));
      const code = e instanceof ApiError && e.code ? e.code : 'ERROR';
      // The card may have changed elsewhere (e.g. its limit in another tab): show what the server has now.
      if (code === 'SCA_FAILED') {
        onChanged();
      }
      return code;
    } finally {
      setBusy(false);
    }
  }

  const toggle = (next: Panel) => {
    setError(null);
    setNotice(null);
    setPanel((current) => (current === next ? 'none' : next));
  };
  const frozen = card.status === 'Frozen';

  return (
    <article className="card-panel" aria-label={cardName(card)}>
      <div className="card-head">
        <strong>{cardName(card)}</strong>
        <span className="muted">{card.holderName}</span>
        <span className="spacer" />
        <span className={frozen ? 'card-status frozen' : 'card-status'}>{card.status.toUpperCase()}</span>
      </div>
      <p>
        Limit: {money(card.dailyLimit, 'EUR')}/day
        <span className="muted">
          {' '}
          · spent today {money(card.spentToday, 'EUR')} · expires {expiry(card.expiryDate)}
          {card.type === 'Physical' && (card.hasPin ? ' · PIN set' : ' · no PIN')}
        </span>
      </p>

      <div className="controls">
        {frozen ? (
          <button type="button" disabled={busy} onClick={() => run(() => unfreezeCard(card.id), 'Card unfrozen. It works again.')}>
            Unfreeze card
          </button>
        ) : (
          <button type="button" disabled={busy} onClick={() => run(() => freezeCard(card.id), 'Card frozen. Payments with it are refused until you unfreeze it.')}>
            Freeze Card (Instant Lock)
          </button>
        )}
        {card.type === 'Physical' && (
          <button type="button" className="secondary" aria-expanded={panel === 'pin'} onClick={() => toggle('pin')}>
            Change Card PIN via SCA
          </button>
        )}
        <button type="button" className="secondary" aria-expanded={panel === 'limit'} onClick={() => toggle('limit')}>
          Change limit
        </button>
        <button type="button" className="secondary" aria-expanded={panel === 'cancel'} onClick={() => toggle('cancel')}>
          Cancel card
        </button>
      </div>

      {panel === 'limit' && (
        <LimitForm card={card} busy={busy} onSubmit={(limit, code) => run(() => changeCardLimit(card.id, { dailyLimit: limit, totpCode: code }), `Daily limit is now ${money(limit, 'EUR')}.`)} />
      )}
      {panel === 'pin' && (
        <PinForm busy={busy} onSubmit={(pin, code) => run(() => changeCardPin(card.id, { newPin: pin, totpCode: code }), 'PIN changed.')} />
      )}
      {panel === 'cancel' && (
        <div className="warning" role="group" aria-label="Confirm cancelling">
          <p>Cancelling is permanent: this card can never be used again.</p>
          <div className="controls">
            <button type="button" className="danger" disabled={busy} onClick={() => run(() => cancelCard(card.id), 'Card cancelled.')}>
              Yes, cancel this card
            </button>
            <button type="button" className="secondary" onClick={() => setPanel('none')}>
              Keep it
            </button>
          </div>
        </div>
      )}

      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
      {notice && (
        <p className="success" role="status">
          {notice}
        </p>
      )}
    </article>
  );
}

function CodeField({ value, onChange }: { value: string; onChange: (value: string) => void }) {
  return (
    <label>
      Code from your authenticator app
      <input
        inputMode="numeric"
        autoComplete="one-time-code"
        maxLength={6}
        value={value}
        onChange={(e) => onChange(e.target.value.replace(/\D/g, ''))}
      />
    </label>
  );
}

// Raising the limit needs the 2FA code (SCA), lowering it doesn't (ADR-S006).
function LimitForm({ card, busy, onSubmit }: { card: CardView; busy: boolean; onSubmit: (limit: number, code?: string) => Promise<true | string> }) {
  const [limit, setLimit] = useState(String(card.dailyLimit));
  const [code, setCode] = useState('');
  const [problem, setProblem] = useState<string | null>(null);
  // Set when the server asked for the code although the limit on screen said lowering (it changed elsewhere).
  const [codeRequired, setCodeRequired] = useState(false);
  const value = parseAmount(limit);
  const raising = codeRequired || (value !== null && value > card.dailyLimit);

  async function submit(event: FormEvent) {
    event.preventDefault();
    const issue = limitProblem(limit) ?? (raising && code.length !== 6 ? 'Raising the limit needs the 6-digit code from your authenticator app.' : null);
    setProblem(issue);
    if (issue || value === null) {
      return;
    }
    const result = await onSubmit(value, raising ? code : undefined);
    if (result !== true) {
      setCode('');
      if (result === 'SCA_FAILED') {
        setCodeRequired(true);
      }
    }
  }

  return (
    <form className="card-form" onSubmit={submit} aria-label="Change limit">
      <label>
        New daily limit in EUR (up to {money(maxDailyLimit, 'EUR')})
        <input inputMode="decimal" value={limit} onChange={(e) => setLimit(e.target.value)} />
      </label>
      {raising && <CodeField value={code} onChange={setCode} />}
      {problem && (
        <p className="field-error" role="alert">
          {problem}
        </p>
      )}
      <button type="submit" disabled={busy}>
        Save limit
      </button>
    </form>
  );
}

function PinForm({ busy, onSubmit }: { busy: boolean; onSubmit: (pin: string, code: string) => Promise<true | string> }) {
  const [pin, setPin] = useState('');
  const [code, setCode] = useState('');
  const [problem, setProblem] = useState<string | null>(null);

  async function submit(event: FormEvent) {
    event.preventDefault();
    const issue = pinProblem(pin) ?? (code.length !== 6 ? 'Enter the 6-digit code from your authenticator app.' : null);
    setProblem(issue);
    if (issue) {
      return;
    }
    if ((await onSubmit(pin, code)) !== true) {
      setCode('');
    }
  }

  return (
    <form className="card-form" onSubmit={submit} aria-label="Change PIN">
      <label>
        New PIN (4 digits)
        <input
          type="password"
          inputMode="numeric"
          autoComplete="off"
          maxLength={4}
          value={pin}
          onChange={(e) => setPin(e.target.value.replace(/\D/g, ''))}
        />
      </label>
      <CodeField value={code} onChange={setCode} />
      {problem && (
        <p className="field-error" role="alert">
          {problem}
        </p>
      )}
      <button type="submit" disabled={busy}>
        Change PIN
      </button>
    </form>
  );
}

function IssueForm({ accounts, onIssued }: { accounts: AccountView[]; onIssued: (issued: IssuedCard) => void }) {
  // A card pays from one of the user's own active accounts; a shared vault (group account) can't have one.
  const eligible = accounts.filter((a) => a.type !== 'Group' && a.status === 'Active');
  const [accountId, setAccountId] = useState(eligible[0]?.id ?? '');
  const [type, setType] = useState<'Virtual' | 'Physical'>('Virtual');
  const [limit, setLimit] = useState(String(defaultDailyLimit));
  const [pin, setPin] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  if (eligible.length === 0) {
    return <p className="muted">You need an active account before a card can be issued.</p>;
  }

  async function submit(event: FormEvent) {
    event.preventDefault();
    const problem = limitProblem(limit) ?? (type === 'Physical' ? pinProblem(pin) : null);
    setError(problem);
    if (problem) {
      return;
    }
    setBusy(true);
    try {
      const issued = await issueCard({ accountId, type, dailyLimit: parseAmount(limit) ?? defaultDailyLimit, pin: type === 'Physical' ? pin : undefined });
      setPin('');
      onIssued(issued);
    } catch (e) {
      setError(errorMessage(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <form onSubmit={submit} aria-label="Issue a card">
      <label>
        Account
        <select value={accountId} onChange={(e) => setAccountId(e.target.value)}>
          {eligible.map((a) => (
            <option key={a.id} value={a.id}>
              {iban(a.iban)} ({a.currency})
            </option>
          ))}
        </select>
      </label>
      <fieldset className="inline">
        <legend>Card type</legend>
        <label>
          <input type="radio" name="cardType" checked={type === 'Virtual'} onChange={() => setType('Virtual')} />
          Virtual
        </label>
        <label>
          <input type="radio" name="cardType" checked={type === 'Physical'} onChange={() => setType('Physical')} />
          Physical
        </label>
      </fieldset>
      <label>
        Daily limit in EUR (up to {money(maxDailyLimit, 'EUR')})
        <input inputMode="decimal" value={limit} onChange={(e) => setLimit(e.target.value)} />
      </label>
      {type === 'Physical' && (
        <label>
          PIN (4 digits)
          <input
            type="password"
            inputMode="numeric"
            autoComplete="off"
            maxLength={4}
            value={pin}
            onChange={(e) => setPin(e.target.value.replace(/\D/g, ''))}
          />
        </label>
      )}
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
      <button type="submit" disabled={busy}>
        {busy ? 'Issuing…' : 'Issue card'}
      </button>
    </form>
  );
}

// The full number exists only in the issue response, so it is shown once and then only the last four digits.
function IssuedNotice({ issued, onDone }: { issued: IssuedCard; onDone: () => void }) {
  return (
    <div className="success-box" role="status">
      <p>
        <strong>{cardName(issued.card)} issued.</strong> Card number:{' '}
        <span className="mono">{issued.cardNumber.replace(/(.{4})/g, '$1 ').trim()}</span>, expires {expiry(issued.card.expiryDate)}.
      </p>
      <p className="muted">This is the only time the full number is shown; afterwards only the last four digits.</p>
      <button type="button" className="secondary" onClick={onDone}>
        Done
      </button>
    </div>
  );
}

function RoundUpSummary({ settings, assets }: { settings: RoundUpSettingsView; assets: AssetView[] }) {
  const name = (symbol: string) => assets.find((a) => a.symbol === symbol)?.name ?? symbol;
  return (
    <>
      <p>
        Status: <strong>{settings.enabled ? 'ENABLED' : 'OFF'}</strong> · Multiplier: <strong>{settings.multiplier}×</strong>
      </p>
      <p>
        {settings.allocations.length === 0
          ? 'No assets chosen yet.'
          : `Asset: ${settings.allocations.map((a) => `${name(a.asset)} (${a.asset}) ${a.percent}%`).join(', ')}`}
      </p>
      <p className="muted">Every card payment is rounded up to the next whole euro and the difference is invested.</p>
      <Link to="/investments/round-ups">Change round-up settings</Link>
    </>
  );
}
