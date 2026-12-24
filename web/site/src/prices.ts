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
