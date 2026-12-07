import type { ReactNode } from 'react';

/** One part of a page with its own loading text and error, so one failing call doesn't hide the others. */
export function Section<T>({ error, loaded, children }: { error?: string; loaded?: T; children: (data: T) => ReactNode }) {
  if (loaded !== undefined) {
    return (
      <>
        {/* A reload failed: the last data stays, but say it may be out of date. */}
        {error && (
          <p className="warning" role="alert">
            Couldn't refresh: {error}
          </p>
        )}
        {children(loaded)}
      </>
    );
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
