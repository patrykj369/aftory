// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useCallback, useEffect, useState } from 'react';
import { ApiError } from '../api/client';

export type Loaded<T> = { kind: 'loading' } | { kind: 'failed'; status: number } | { kind: 'ready'; value: T };

/**
 * Reads something for a screen and lets go of the answer when the question changes. `load` is a stable function
 * (useCallback); a new one starts over, `reload` asks again and keeps what is on the screen until the answer comes.
 */
export function useLoaded<T>(load: (signal: AbortSignal) => Promise<T>): [Loaded<T>, () => void] {
  const [version, setVersion] = useState(0);
  const [result, setResult] = useState<{ load: unknown; state: Loaded<T> } | null>(null);
  useEffect(() => {
    const controller = new AbortController();
    load(controller.signal).then(
      (value) => !controller.signal.aborted && setResult({ load, state: { kind: 'ready', value } }),
      (err: unknown) => !controller.signal.aborted && setResult({ load, state: { kind: 'failed', status: err instanceof ApiError ? err.status : 0 } }),
    );
    return () => controller.abort();
  }, [load, version]);
  const reload = useCallback(() => setVersion((v) => v + 1), []);
  return [result?.load === load ? result.state : { kind: 'loading' }, reload];
}

/** Why the server refused, in the language of the screen; `fallback` when it did not say. */
export const problemText = (err: unknown, fallback: string) =>
  err instanceof ApiError && err.errors ? Object.values(err.errors).flat().join(' ') : err instanceof ApiError && err.detail ? err.detail : fallback;
