import { useCallback, useEffect, useRef, useState, type AnimationEvent, type CSSProperties, type FormEvent } from 'react';
import { createPortal } from 'react-dom';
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
import { Collapse } from '../components/Collapse';
import { Icon } from '../components/Icon';
import { nearestStep, wrap } from '../components/loop';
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
  const closeIssued = useCallback(() => setIssued(null), []);

  return (
    <div className="cards">
      <h1>Card management &amp; security</h1>
      <p className="page-intro">Freeze a card in one click, change its PIN or daily limit, or order a new card.</p>
      <section className="card" aria-labelledby="cards-title">
        <h2 id="cards-title">My cards</h2>
        <Section error={cards.error} loaded={cards.data}>
          {(c) => <CardList cards={c} onChanged={cards.reload} />}
        </Section>
      </section>

      <section className="card" aria-labelledby="issue-title">
        <h2 id="issue-title">Issue a new card</h2>
        {issued && <IssuedNotice issued={issued} onDone={closeIssued} />}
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

/**
 * The card drawn as a real one: faceted metal (silver for a physical card, navy for a virtual one), the bank's name, a
 * chip, embossed digits and the EG monogram printed big in a gold shade behind them. A frozen card is covered in ice;
 * when it is frozen or unfrozen while on screen the ice grows or melts (`freezing` / `thawing`, until the frost
 * animation ends). Decorative: the same facts are in the text next to it.
 */
export function BankCard({ card, fullNumber }: { card: CardView; fullNumber?: string }) {
  // The status this card was last drawn with, to notice a freeze or unfreeze happening now rather than on load.
  const [shownStatus, setShownStatus] = useState(card.status);
  const [change, setChange] = useState<'freezing' | 'thawing' | null>(null);
  if (card.status !== shownStatus) {
    setShownStatus(card.status);
    setChange(card.status === 'Frozen' ? 'freezing' : shownStatus === 'Frozen' ? 'thawing' : null);
  }
  const classes = ['bank-card', card.type === 'Virtual' && 'virtual', card.status === 'Frozen' && 'frozen', change]
    .filter(Boolean)
    .join(' ');
  // The frost is the last animation to finish in both directions.
  const onAnimationEnd = (e: AnimationEvent<HTMLDivElement>) => {
    if (e.animationName === 'bank-card-frost') {
      setChange(null);
    }
  };
  return (
    <div className={classes} aria-hidden="true" onAnimationEnd={onAnimationEnd}>
      <div className="bank-card-emblem">
        <span />
      </div>
      <div className="bank-card-top">
        <span className="bank-card-brand">
          <img src="/euroglobe-logo-192.png" alt="" />
          <span>
            EuroGlobe<small>Bank</small>
          </span>
        </span>
      </div>
      <div className="bank-card-middle">
        <svg className="bank-card-chip" viewBox="0 0 42 32">
          <defs>
            <linearGradient id="bank-card-chip-gold" x1="0" y1="0" x2="1" y2="1">
              <stop offset="0" stopColor="#f6e7b8" />
              <stop offset="0.35" stopColor="#d9b86c" />
              <stop offset="0.55" stopColor="#c39a4b" />
              <stop offset="0.8" stopColor="#f0dca0" />
              <stop offset="1" stopColor="#c9a259" />
            </linearGradient>
          </defs>
          <rect x="0.5" y="0.5" width="41" height="31" rx="5" fill="url(#bank-card-chip-gold)" stroke="#8a6a2c" strokeOpacity="0.6" />
          <g fill="none" stroke="#6e5220" strokeOpacity="0.55" strokeWidth="0.9">
            <rect x="14" y="8" width="14" height="16" rx="3.5" />
            <path d="M1 11H14M1 21H14M28 11H41M28 21H41M21 1V8M21 24V31" />
          </g>
        </svg>
      </div>
      <div className="bank-card-number">{fullNumber ?? `•••• •••• •••• ${card.maskedNumber.slice(-4)}`}</div>
      <div className="bank-card-bottom">
        <span>
          <small>Card holder</small>
          {card.holderName}
        </span>
        <span className="bank-card-expires">
          <small>Expires</small>
          {expiry(card.expiryDate)}
        </span>
      </div>
    </div>
  );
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
      {open.length > 0 && <CardCarousel cards={open} onChanged={onChanged} />}
      {cancelled.length > 0 && <CancelledCards cards={cancelled} />}
    </>
  );
}

/**
 * One card at a time, as in a banking app, in an endless loop (1 2 3 1 2 3 …): the chosen card in the middle with its
 * neighbours peeking at the sides, arrows (or the dots, or a click on a side card) to slide between them, and the
 * chosen card's details and buttons underneath. The cards near the middle stay on the page, so a freeze still plays
 * its animation.
 */
function CardCarousel({ cards, onChanged }: { cards: CardView[]; onChanged: () => void }) {
  const [step, setStep] = useState(0);
  const count = cards.length;
  // A cancelled card leaves the list; wrap() lands on the card that took its place.
  const current = wrap(step, count);
  const card = cards[current];
  const several = count > 1;
  // The chosen card and two on each side (the outer ones wait off the stage to slide in).
  const shown = several ? [-2, -1, 0, 1, 2] : [0];

  return (
    <div className="card-carousel">
      <div className="carousel-stage">
        {shown.map((offset) => {
          const at = step + offset;
          const c = cards[wrap(at, count)];
          return (
            // The key follows the step, so a card keeps its place while it slides, and the card, so a slot that now
            // shows another card starts fresh (no freeze animation borrowed from the card it showed before).
            <div key={`${at}-${c.id}`} className={offset === 0 ? 'carousel-slot current' : 'carousel-slot'} style={{ '--k': offset } as CSSProperties} onClick={() => setStep(at)}>
              <BankCard card={c} />
            </div>
          );
        })}
        {several && (
          <>
            <button type="button" className="carousel-arrow prev" aria-label="Previous card" onClick={() => setStep(step - 1)}>
              <Icon name="left" />
            </button>
            <button type="button" className="carousel-arrow next" aria-label="Next card" onClick={() => setStep(step + 1)}>
              <Icon name="right" />
            </button>
          </>
        )}
      </div>
      {several && (
        <div className="carousel-dots">
          {cards.map((c, i) => (
            <button key={c.id} type="button" aria-label={cardName(c)} aria-current={i === current} onClick={() => setStep(nearestStep(step, i, count))} />
          ))}
        </div>
      )}
      <CardPanel key={card.id} card={card} onChanged={onChanged} />
    </div>
  );
}

/** How many cancelled cards are listed before "Show more". */
const cancelledShown = 3;

/** The cancelled cards: the first few, and the rest behind a "Show N more" button that slides them open. */
function CancelledCards({ cards }: { cards: CardView[] }) {
  const [all, setAll] = useState(false);
  const rest = cards.slice(cancelledShown);
  return (
    <div className="cancelled-cards">
      <h3>Cancelled cards</h3>
      <ul className="muted">
        {cards.slice(0, cancelledShown).map((card) => (
          <li key={card.id}>{cardName(card)}</li>
        ))}
      </ul>
      <Collapse open={all}>
        <ul className="muted">
          {rest.map((card) => (
            <li key={card.id}>{cardName(card)}</li>
          ))}
        </ul>
      </Collapse>
      {rest.length > 0 && (
        <button type="button" className="link" aria-expanded={all} onClick={() => setAll((a) => !a)}>
          {all ? 'Show fewer' : `Show ${rest.length} more`}
        </button>
      )}
    </div>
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
      <div className="card-details">
          <div className="card-head">
            <strong>{cardName(card)}</strong>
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

          {/* An action bar as in a banking app: an icon and a short word on each button. The spec's full button names
              (SCR-21 "Freeze Card (Instant Lock)", "Change Card PIN via SCA") are the buttons' accessible names and
              tooltips. */}
          <div className="card-actions">
            {frozen ? (
              <button type="button" className="card-action primary" aria-label="Unfreeze card" title="Unfreeze card" disabled={busy} onClick={() => run(() => unfreezeCard(card.id), 'Card unfrozen. It works again.')}>
                <Icon name="unlock" size={22} />
                Unfreeze
              </button>
            ) : (
              <button type="button" className="card-action primary" aria-label="Freeze Card (Instant Lock)" title="Freeze Card (Instant Lock)" disabled={busy} onClick={() => run(() => freezeCard(card.id), 'Card frozen. Payments with it are refused until you unfreeze it.')}>
                <Icon name="snowflake" size={22} />
                Freeze
              </button>
            )}
            {card.type === 'Physical' && (
              <button type="button" className="card-action" aria-label="Change Card PIN via SCA" title="Change Card PIN via SCA" aria-expanded={panel === 'pin'} onClick={() => toggle('pin')}>
                <Icon name="key" size={22} />
                PIN
              </button>
            )}
            <button type="button" className="card-action" aria-label="Change limit" title="Change the daily limit" aria-expanded={panel === 'limit'} onClick={() => toggle('limit')}>
              <Icon name="gauge" size={22} />
              Limit
            </button>
            <button type="button" className="card-action" aria-label="Cancel card" title="Cancel the card for good" aria-expanded={panel === 'cancel'} onClick={() => toggle('cancel')}>
              <Icon name="ban" size={22} />
              Cancel
            </button>
          </div>

          <Collapse open={panel === 'limit'}>
            <LimitForm card={card} busy={busy} onSubmit={(limit, code) => run(() => changeCardLimit(card.id, { dailyLimit: limit, totpCode: code }), `Daily limit is now ${money(limit, 'EUR')}.`)} />
          </Collapse>
          <Collapse open={panel === 'pin'}>
            <PinForm busy={busy} onSubmit={(pin, code) => run(() => changeCardPin(card.id, { newPin: pin, totpCode: code }), 'PIN changed.')} />
          </Collapse>
          <Collapse open={panel === 'cancel'}>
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
          </Collapse>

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
      </div>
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
      {raising && (
        <div className="reveal">
          <CodeField value={code} onChange={setCode} />
        </div>
      )}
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
/**
 * The new card drawn with its full number, shown this once (afterwards only the last four digits), in a window over the
 * page as banks do: nothing else can be done until Done (or Esc), so the number can't stay on screen unnoticed or be
 * replaced by the next new card. The browser's Back keeps it open with a reminder, and reloading or leaving the site
 * asks first.
 */
function IssuedNotice({ issued, onDone }: { issued: IssuedCard; onDone: () => void }) {
  const [copied, setCopied] = useState(false);
  // Someone tried to leave with the browser's Back button: say why the window is still here.
  const [triedToLeave, setTriedToLeave] = useState(false);
  const doneButton = useRef<HTMLButtonElement>(null);
  const leaving = useRef(false);
  const number = issued.cardNumber.replace(/(.{4})/g, '$1 ').trim();

  // Closing on purpose: drop the extra history step added below, then close.
  const finish = useCallback(() => {
    leaving.current = true;
    if ((window.history.state as { newCard?: boolean } | null)?.newCard) {
      window.history.back();
    }
    onDone();
  }, [onDone]);

  useEffect(() => {
    doneButton.current?.focus();
    const before = document.body.style.overflow;
    document.body.style.overflow = 'hidden';
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        finish();
      }
    };
    // Reloading, closing the tab or typing another address: the browser asks "Leave site?" first.
    const onBeforeUnload = (e: BeforeUnloadEvent) => {
      e.preventDefault();
      e.returnValue = '';
    };
    // Back: an extra history step on this page catches it, so the number isn't lost without Done.
    if (!(window.history.state as { newCard?: boolean } | null)?.newCard) {
      window.history.pushState({ newCard: true }, '');
    }
    const onPopState = () => {
      if (!leaving.current) {
        window.history.pushState({ newCard: true }, '');
        setTriedToLeave(true);
      }
    };
    window.addEventListener('keydown', onKey);
    window.addEventListener('beforeunload', onBeforeUnload);
    window.addEventListener('popstate', onPopState);
    return () => {
      document.body.style.overflow = before;
      window.removeEventListener('keydown', onKey);
      window.removeEventListener('beforeunload', onBeforeUnload);
      window.removeEventListener('popstate', onPopState);
    };
  }, [finish]);

  async function copy() {
    try {
      await navigator.clipboard.writeText(issued.cardNumber);
      setCopied(true);
    } catch {
      // The browser didn't allow it; the number is on the card to copy by hand.
    }
  }

  return createPortal(
    <div className="modal-backdrop">
      <div className="new-card" role="dialog" aria-modal="true" aria-labelledby="new-card-title">
        <BankCard card={issued.card} fullNumber={number} />
        <div className="new-card-text">
          <p className="new-card-title" id="new-card-title">
            Your new {issued.card.type.toLowerCase()} card is ready
          </p>
          <p className="sr-only">
            Card number {number}, expires {expiry(issued.card.expiryDate)}.
          </p>
          <p className="muted">For your security, the full card number is shown only now. Afterwards you will see only its last four digits.</p>
          {triedToLeave && (
            <p className="warning" role="alert">
              Save the card number first, then press Done. It won't be shown again.
            </p>
          )}
          <div className="controls">
            <button type="button" className="secondary" onClick={copy}>
              {copied ? 'Copied' : 'Copy card number'}
            </button>
            <button ref={doneButton} type="button" onClick={finish}>
              Done
            </button>
          </div>
        </div>
      </div>
    </div>,
    document.body,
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
      <Link className="action-link" to="/investments/round-ups">Change round-up settings</Link>
    </>
  );
}
