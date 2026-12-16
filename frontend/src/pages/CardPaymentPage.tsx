import { useState, type FormEvent } from 'react';
import { Link } from 'react-router-dom';
import { errorMessage } from '../api/client';
import { getAccounts, getCards, payByCard } from '../api/endpoints';
import type { AccountView, CardPaymentReceipt, CardView } from '../api/types';
import { useLoad } from '../api/useLoad';
import { Section } from '../components/Section';
import { invalidAmount, money, parseAmount } from '../format';

// A card payment at a shop (stands in for the card terminal, ADR-P001), then the SCR-22 receipt.
export function CardPaymentPage() {
  const cards = useLoad(getCards);
  const accounts = useLoad(getAccounts);
  const [receipt, setReceipt] = useState<{ value: CardPaymentReceipt; accountId: string } | null>(null);

  return (
    <div className="card-payment">
      <h1>Card payment</h1>
      <p className="page-intro">Pay a shop or service with one of your cards.</p>
      <section className="card" aria-labelledby="payment-title">
        <h2 id="payment-title">{receipt ? 'Payment successful' : 'Pay by card'}</h2>
        {receipt ? (
          <Receipt receipt={receipt.value} accountId={receipt.accountId} onNew={() => setReceipt(null)} />
        ) : (
          <Section error={cards.error} loaded={cards.data}>
            {(c) => (
              <PaymentForm
                // A cancelled card can never pay again, so it isn't offered; a frozen one stays to show it being declined.
                cards={c.filter((card) => card.status !== 'Cancelled')}
                accounts={accounts.data}
                accountsError={accounts.error}
                onPaid={(value, accountId) => setReceipt({ value, accountId })}
              />
            )}
          </Section>
        )}
      </section>
    </div>
  );
}

// The accounts are only needed for the card's currency, so the form shows as soon as the cards are loaded.
function PaymentForm({
  cards,
  accounts,
  accountsError,
  onPaid,
}: {
  cards: CardView[];
  accounts?: AccountView[];
  accountsError?: string;
  onPaid: (receipt: CardPaymentReceipt, accountId: string) => void;
}) {
  const [cardId, setCardId] = useState(cards[0]?.id ?? '');
  const [merchant, setMerchant] = useState('');
  const [amount, setAmount] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  if (cards.length === 0) {
    return <p className="muted">You have no card yet.</p>;
  }
  const card = cards.find((c) => c.id === cardId) ?? cards[0];
  // The card's account decides the currency. Without it there is no paying: guessing could charge EUR on a USD card.
  const currency = accounts?.find((a) => a.id === card.accountId)?.currency;
  const currencyProblem = accountsError
    ? `The card's currency is unknown, because your accounts couldn't be loaded: ${accountsError}`
    : accounts && !currency && "The card's currency is unknown, because its account wasn't found.";

  async function submit(event: FormEvent) {
    event.preventDefault();
    setError(null);
    const value = parseAmount(amount);
    if (value === null) {
      setError(invalidAmount);
      return;
    }
    setBusy(true);
    try {
      const receipt = await payByCard(card.id, { amount: value, currency: currency!, merchant });
      onPaid(receipt, card.accountId);
    } catch (e) {
      setError(errorMessage(e));
      setBusy(false);
    }
  }

  return (
    <form onSubmit={submit} aria-label="Pay by card">
      <label>
        Card
        <select value={card.id} onChange={(e) => setCardId(e.target.value)}>
          {cards.map((c) => (
            <option key={c.id} value={c.id}>
              {c.type} {c.maskedNumber}
              {c.status !== 'Active' && ` (${c.status})`}
            </option>
          ))}
        </select>
      </label>
      <label>
        Merchant
        <input required value={merchant} onChange={(e) => setMerchant(e.target.value)} placeholder="Caffeine Roasters Vilnius" />
      </label>
      <label>
        Amount{currency && ` in ${currency}`}
        <input inputMode="decimal" required value={amount} onChange={(e) => setAmount(e.target.value)} />
      </label>
      {currencyProblem && (
        <p className="error" role="alert">
          {currencyProblem}
        </p>
      )}
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
      <button type="submit" disabled={busy || !currency}>
        {busy ? 'Paying…' : 'Pay'}
      </button>
    </form>
  );
}

function Receipt({ receipt, accountId, onNew }: { receipt: CardPaymentReceipt; accountId: string; onNew: () => void }) {
  const m = (value: number) => money(value, receipt.currency);
  return (
    <>
      <table aria-label="Receipt">
        <tbody>
          <tr>
            <th>Merchant</th>
            <td className="num">{receipt.merchant}</td>
          </tr>
          <tr>
            <th>Base amount</th>
            <td className="num">{m(receipt.amount)}</td>
          </tr>
          <tr>
            <th>Round-up</th>
            <td className="num">+{m(receipt.roundUpAmount)}</td>
          </tr>
          <tr>
            <th>Total charged</th>
            <td className="num">{m(receipt.totalCharged)}</td>
          </tr>
        </tbody>
      </table>
      <p className="muted">
        The round-up is invested and charged separately if round-ups are on (EUR payments only).
      </p>
      <p className="action-links">
        <Link className="action-link" to={`/accounts/${accountId}`}>View in Ledger</Link>
        <Link className="action-link" to="/investments">Go to Portfolio</Link>
        <button type="button" className="action-link" onClick={onNew}>
          New payment
        </button>
      </p>
    </>
  );
}
