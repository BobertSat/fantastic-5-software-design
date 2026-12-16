import { useState } from 'react';
import { Link } from 'react-router-dom';
import { errorMessage } from '../api/client';
import { freezeCard, getCards, unfreezeCard } from '../api/endpoints';
import type { CardView } from '../api/types';
import { useLoad } from '../api/useLoad';
import { money } from '../format';
import { cardName } from '../pages/CardsPage';

// SCR-05 "ACTIVE CARDS": "Debit (..4092) - ACTIVE | Daily Limit: EUR 1,500.00" and [ Freeze Card ], which toggles the
// card between ACTIVE and FROZEN instantly; everything else is on SCR-21 (/cards).
export function ActiveCards() {
  const cards = useLoad(getCards);
  const open = cards.data?.filter((c) => c.status !== 'Cancelled');

  return (
    <section className="card" aria-labelledby="active-cards-title">
      <h2 id="active-cards-title">Active cards</h2>
      {/* Only a part of the overview: if it can't load, say so quietly instead of an error over the whole page. */}
      {cards.error && !open && <p className="muted">Your cards couldn't be loaded right now.</p>}
      {open && open.length === 0 && (
        <p className="muted">
          No cards yet. <Link className="action-link" to="/cards">Issue a card</Link>
        </p>
      )}
      {open && open.length > 0 && (
        <>
          <ul className="card-rows">
            {open.map((card) => (
              <CardRow key={card.id} card={card} onChanged={cards.reload} />
            ))}
          </ul>
          <Link className="action-link" to="/cards">Manage cards</Link>
        </>
      )}
    </section>
  );
}

function CardRow({ card, onChanged }: { card: CardView; onChanged: () => void }) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const frozen = card.status === 'Frozen';

  async function toggle() {
    setError(null);
    setBusy(true);
    try {
      await (frozen ? unfreezeCard(card.id) : freezeCard(card.id));
      onChanged();
    } catch (e) {
      setError(errorMessage(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <li>
      <span>
        {cardName(card)} – <strong>{card.status.toUpperCase()}</strong> | Daily limit: {money(card.dailyLimit, 'EUR')}
      </span>
      <button type="button" className={frozen ? undefined : 'secondary'} disabled={busy} onClick={toggle} aria-label={`${frozen ? 'Unfreeze' : 'Freeze'} ${cardName(card)}`}>
        {frozen ? 'Unfreeze' : 'Freeze Card'}
      </button>
      {error && (
        <span className="error" role="alert">
          {error}
        </span>
      )}
    </li>
  );
}
