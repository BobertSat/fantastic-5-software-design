import { useEffect, useState } from 'react';
import { errorMessage } from './client';

interface Loaded<T> {
  data?: T;
  error?: string;
  /** Loads again, e.g. after a change; the old data stays on screen meanwhile. */
  reload: () => void;
}

/** Runs a GET when the page opens and on reload(). Only for reads: React may run it twice in development. */
export function useLoad<T>(load: () => Promise<T>): Loaded<T> {
  const [state, setState] = useState<{ data?: T; error?: string }>({});
  const [version, setVersion] = useState(0);

  useEffect(() => {
    let active = true;
    load()
      .then((data) => {
        if (active) {
          setState({ data });
        }
      })
      .catch((e: unknown) => {
        if (active) {
          setState((s) => ({ ...s, error: errorMessage(e) }));
        }
      });
    return () => {
      active = false;
    };
    // `load` is a new function on every render; reloading is driven by `version` only.
  }, [version]);

  return { ...state, reload: () => setVersion((v) => v + 1) };
}
