// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// What the site and the shop (src/Shop) must agree on, and that a build without a shop sells nothing.
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { routes } from './allRoutes';
import Pricing from './components/Pricing';
import { TermsPage } from './components/pages';
import { copy } from './i18n';
import { PageProvider } from './page';
import { PLANS, yearly } from './prices';
import { pathOf } from './routes';
import { amounts, HAS_SHOP, orderIn } from './shop';

const shop = (f: string) => readFileSync(fileURLToPath(new URL(`../../../src/Shop/${f}`, import.meta.url)), 'utf8');

describe('the shop', () => {
  it('has the same prices as the site', () => {
    const theirs = [...shop('Plans.cs').matchAll(/\[(\d+)\] = (\d+)_00/g)].map((m) => [Number(m[1]), Number(m[2])]);
    expect(theirs).toEqual(PLANS.map((p) => [p.limit, p.month]));
    for (const [, month] of theirs) expect(amounts(yearly(month!), 0, 'PL').net).toBe((month! * 100 * 12) / 10 * 8);
  });
  it('sends buyers back to the page that sells', () => {
    expect(shop('ShopOptions.cs')).toContain(`"${pathOf('buy', 'pl')}" : "${pathOf('buy', 'en')}"`);
  });
  it('adds VAT in Poland only', () => {
    expect(amounts(299, 23, 'PL')).toEqual({ net: 29900, vat: 6877, total: 36777 });
    expect(amounts(2870.4, 23, 'PL')).toEqual({ net: 287040, vat: 66019, total: 353059 });
    expect(amounts(299, 23, 'DE').total).toBe(29900);
    expect(amounts(299, 0, 'PL').vat).toBe(0);
  });
  it('reads an order from the address only when it is one', () => {
    expect(orderIn(`#order=${'a1'.repeat(16)}`)).toBe('a1'.repeat(16));
    for (const no of ['', '#pricing', '#order=', '#order=../offer', `#order=${'a'.repeat(33)}`]) expect(orderIn(no)).toBeNull();
  });
  it('is on the site only when the build has its address', () => {
    expect(routes.some((r) => r.page === 'buy')).toBe(HAS_SHOP);
    const html = renderToStaticMarkup(<PageProvider value={routes[0]!}><Pricing t={copy.en} lang="en" /></PageProvider>);
    expect(html.includes('buy.html')).toBe(HAS_SHOP);
  });
  it('the terms are shown without the title and the remark about the document', () => {
    for (const [lang, words] of [['en', 'license key'], ['pl', 'klucz']] as const) {
      const html = renderToStaticMarkup(<PageProvider value={{ page: 'terms', lang, root: './', other: '' }}><TermsPage /></PageProvider>);
      expect(html).toContain(words);
      expect(html).toContain('/blob/main/legal/');
      expect(html).not.toMatch(/&gt;|SPDX|<p># /);
    }
  });
});
