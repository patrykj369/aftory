// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The price list the owner set (docs/79 §3a): active installations and the net price in PLN.
// A year costs twelve months less 20%. prices.test.ts compares this with the document and the agreement.
import type { Lang } from './i18n';

export const FREE_LIMIT = 10;
export const PLANS = [
  { limit: 50, month: 299 },
  { limit: 200, month: 799 },
  { limit: 1000, month: 1999 },
] as const;

/** In grosze first, so that no floating point remainder reaches the page. */
export const yearly = (month: number) => Math.round(month * 100 * 12 * 0.8) / 100;

const group = (n: number, sep: string) => String(n).replace(/\B(?=(\d{3})+$)/g, sep);

export function count(n: number, lang: Lang): string {
  return lang === 'pl' ? (n < 10_000 ? String(n) : group(n, '\u00a0')) : group(n, ',');
}

export function money(amount: number, lang: Lang): string {
  const whole = Math.floor(amount);
  const rest = Math.round((amount - whole) * 100);
  const cents = rest ? String(rest).padStart(2, '0') : '';
  return lang === 'pl' ? `${count(whole, lang)}${cents && `,${cents}`}\u00a0zł` : `PLN\u00a0${count(whole, lang)}${cents && `.${cents}`}`;
}

export const LAST_LIMIT = PLANS[PLANS.length - 1]!.limit;

/** The price of a number of active installations: 0 is the free Community license, null means a quote. */
export function planFor(n: number): { index: number; limit: number; month: number | null } {
  if (n <= FREE_LIMIT) return { index: 0, limit: FREE_LIMIT, month: 0 };
  const i = PLANS.findIndex((p) => n <= p.limit);
  return i < 0 ? { index: PLANS.length + 1, limit: LAST_LIMIT, month: null } : { index: i + 1, limit: PLANS[i]!.limit, month: PLANS[i]!.month };
}

// The slider is 0..100. The limits sit at even distances, so 10 is as easy to
// reach as 1000; between them the count grows evenly. The very end is "over 1000".
export const STOPS: [position: number, count: number][] = [[0, 1], [22, FREE_LIMIT], [46, 50], [70, 200], [94, LAST_LIMIT], [100, LAST_LIMIT + 1]];

export function countAt(position: number): number {
  const p = Math.min(100, Math.max(0, position));
  const i = Math.max(1, STOPS.findIndex(([at]) => p <= at));
  const [a, from] = STOPS[i - 1]!;
  const [b, to] = STOPS[i]!;
  // past the last limit every position means the same: more than the list covers
  return from === LAST_LIMIT ? (p > a ? to : from) : Math.round(from + ((to - from) * (p - a)) / (b - a));
}

export function positionOf(n: number): number {
  const i = Math.max(1, STOPS.findIndex(([, c]) => n <= c));
  const [a, from] = STOPS[i - 1]!;
  const [b, to] = STOPS[i]!;
  return n > LAST_LIMIT ? 100 : a + ((b - a) * (n - from)) / (to - from);
}
