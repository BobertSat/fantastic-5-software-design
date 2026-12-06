import type { ReactNode } from 'react';

/** One part of a page with its own loading text and error, so one failing call doesn't hide the others. */
export function Section<T>({ error, loaded, children }: { error?: string; loaded?: T; children: (data: T) => ReactNode }) {
  if (loaded !== undefined) {
    return <>{children(loaded)}</>;
  }
  if (error) {
    return (
      <p className="error" role="alert">
        {error}
      </p>
    );
  }
  return <p className="muted">Loading…</p>;
}
