// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The site must not show another price than the documents a company agrees to.
import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';
import { copy } from './i18n';
import { countAt, FREE_LIMIT, money, planFor, PLANS, positionOf, yearly } from './prices';

const read = (path: string) => readFileSync(new URL(`../../../${path}`, import.meta.url), 'utf8').replace(/\u00a0/g, ' ');
const plain = (text: string) => text.replace(/\u00a0/g, ' ');

describe('prices', () => {
  it('are the ones in the price list of docs/79', () => {
    const doc = read('docs/79_COMMERCIAL_TERMS.md');
    expect(doc).toContain(`| do ${FREE_LIMIT} (Community) | 0 zł | 0 zł |`);
    for (const p of PLANS) expect(doc).toContain(plain(`| do ${p.limit} | ${money(p.month, 'pl')} | ${money(yearly(p.month), 'pl')} |`));
  });

  it('are the ones in the agreement, in both languages', () => {
    const pl = read('legal/UMOWA_KOMERCYJNA.md');
    const en = read('legal/COMMERCIAL_AGREEMENT.en.md');
    const amounts = (lang: 'pl' | 'en', of: (m: number) => number) => PLANS.map((p) => plain(money(of(p.month), lang)).replace(/ zł|PLN /, '')).join(' / ');
    expect(pl).toContain(`[${amounts('pl', (m) => m)} zł miesięcznie; ${amounts('pl', yearly)} zł rocznie`);
    // the agreement writes monthly amounts without a thousands separator
    expect(en).toContain(`[PLN ${PLANS.map((p) => p.month).join(' / ')} a month; PLN ${amounts('en', yearly)} a year`);
  });

  it('use the free limit of the Community licence', () => {
    expect(read('legal/AFTORY_COMMUNITY.md')).toContain(`**${FREE_LIMIT} Aktywnych Instalacji łącznie**`);
    expect(read('legal/AFTORY_COMMUNITY.en.md')).toContain(`**${FREE_LIMIT} Active Installations in total**`);
  });

  it('match the lowest price named in the questions', () => {
    for (const lang of ['pl', 'en'] as const) expect(plain(copy[lang].faq.items[0]![1])).toContain(plain(money(PLANS[0].month, lang)));
  });

  it('change exactly after each limit', () => {
    expect([1, 10, 11, 50, 51, 200, 201, 1000, 1001].map((n) => planFor(n).month)).toEqual([0, 0, 299, 299, 799, 799, 1999, 1999, null]);
  });

  it('are reachable on the slider, limits and neighbours included', () => {
    for (const n of [1, 10, 50, 200, 1000, 1001]) expect(countAt(positionOf(n))).toBe(n);
    let last = 0;
    for (let p = 0; p <= 100; p += 0.5) {
      expect(countAt(p)).toBeGreaterThanOrEqual(last);
      last = countAt(p);
    }
    expect(last).toBe(1001);
  });
});
