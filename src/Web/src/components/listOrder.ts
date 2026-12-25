// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Searching and sorting a list the screen already holds in full (PSCP-139). Long lists are searched by the server.

/** Whether one of the texts holds what the person typed, upper or lower case. */
export const holds = (wanted: string | undefined, ...texts: (string | null | undefined)[]) =>
  !wanted || texts.some((text) => text?.toLowerCase().includes(wanted.toLowerCase()));

type Key = string | number | null;

/** Sorted by a key; equal rows keep the order they came in, and a missing value is last whichever way the list runs. */
export function sorted<T>(items: readonly T[], key: ((item: T) => Key) | undefined, desc: boolean): T[] {
  if (!key) return desc ? [...items].reverse() : [...items];
  return [...items].sort((x, y) => {
    const a = key(x);
    const b = key(y);
    if (a === null || b === null) return a === b ? 0 : a === null ? 1 : -1;
    const order =
      typeof a === 'string' && typeof b === 'string' ? a.localeCompare(b, undefined, { sensitivity: 'base', numeric: true }) : Number(a) - Number(b);
    return desc ? -order : order;
  });
}
