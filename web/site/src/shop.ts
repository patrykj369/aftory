// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The shop (src/Shop, docs/110) as the site talks to it. A build without SHOP_URL
// sells nothing: no "Buy" button, no purchase page, nothing about payments in the
// privacy text. Nothing is asked of the shop before the purchase page is opened.
const SHOP: string = import.meta.env.SHOP_URL ?? '';
export const HAS_SHOP = SHOP !== '';

export type Offer = {
  test: boolean; terms: string; vatPercent: number; countries: string[];
  seller: { name: string; address: string; taxId: string; email: string };
  /** Whether each plan can be ordered now, by the month and by the year. */
  plans: { installations: number; month: boolean; year: boolean }[];
};
export type Buyer = { company: string; taxId: string; street: string; postalCode: string; city: string; country: string; email: string };
export type Order = {
  number: string; installations: number; yearly: boolean; total: number; buyer: Buyer;
  paid: boolean; paidUntil: string | null; key: string | null; canRenew: boolean; canManage: boolean;
};
export type NewOrder = Buyer & { installations: number; yearly: boolean; total: number; lang: string; terms: string; renews: string | null };
/** Fields the shop did not accept, or why it takes no order; `unavailable` also stands for no answer at all. */
export type Refused = { error: 'fields' | 'price' | 'closed' | 'not_renewable' | 'too_many' | 'missing' | 'unavailable'; fields?: string[] };

async function ask<T>(path: string, body?: unknown): Promise<T | Refused> {
  try {
    const r = await fetch(`${SHOP}${path}`, { ...(body === undefined ? {} : { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) }), credentials: 'omit', referrerPolicy: 'no-referrer' });
    if (r.status === 404) return { error: 'missing' };
    if (r.status === 429) return { error: 'too_many' };
    const answer = (await r.json()) as T | Refused;
    return r.ok || (answer as Refused).error ? answer : { error: 'unavailable' };
  } catch {
    return { error: 'unavailable' };
  }
}
export const isRefused = (x: object): x is Refused => 'error' in x;
export const getOffer = () => ask<Offer>('/offer');
export const getOrder = (token: string) => ask<Order>(`/orders/${token}`);
export const placeOrder = (order: NewOrder) => ask<{ url: string }>('/orders', order);
export const manageUrl = (token: string) => `${SHOP}/manage/${token}`;

/** The order named in the address after `#order=`: it stays in the browser and is not sent with the page. */
export const orderIn = (hash: string): string | null => /^#order=([0-9a-f]{32})$/.exec(hash)?.[1] ?? null;

/** Amounts in grosze, as the shop counts them (src/Shop/Plans.cs). */
export function amounts(net: number, vatPercent: number, country: string): { net: number; vat: number; total: number } {
  const n = Math.round(net * 100);
  const vat = country === 'PL' ? Math.floor((n * vatPercent + 50) / 100) : 0;
  return { net: n, vat, total: n + vat };
}
