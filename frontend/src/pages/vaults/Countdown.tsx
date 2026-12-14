import { useEffect, useState } from 'react';
import { dateTime } from '../../format';

/** The browser's time, ticking every `everyMs`, so countdowns move and buttons turn off when time is up. */
export function useNow(everyMs = 15_000): number {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    const timer = setInterval(() => setNow(Date.now()), everyMs);
    return () => clearInterval(timer);
  }, [everyMs]);
  return now;
}

/** 5 h 12 min left, 12 min left, less than a minute left, or Expired. */
export function timeLeft(ms: number): string {
  if (ms <= 0) {
    return 'Expired';
  }
  const hours = Math.floor(ms / 3_600_000);
  const minutes = Math.floor((ms % 3_600_000) / 60_000);
  if (hours > 0) {
    return `${hours} h ${minutes} min left`;
  }
  return minutes > 0 ? `${minutes} min left` : 'less than a minute left';
}

// The countdown uses the browser's clock, which can differ from the server's (ADR-J002's simulated clock in a demo),
// so the exact expiry time is shown next to it; the server alone decides when a request has expired (ADR-V008).
export function Countdown({ expiresAt, now }: { expiresAt: string; now: number }) {
  return (
    <span title={`Expires ${dateTime(expiresAt)}`}>
      {timeLeft(new Date(expiresAt).getTime() - now)} <span className="muted">(until {dateTime(expiresAt)})</span>
    </span>
  );
}
