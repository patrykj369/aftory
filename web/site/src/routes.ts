// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Every page has one address per language: English at the root, Polish under
// pl/. Articles have their own list in blog/posts.ts; allRoutes.ts joins the two
// for the build. This file stays free of the article texts, because the front
// page uses it too.
import type { Lang } from './i18n';

export type FixedPage = 'home' | 'product' | 'functions' | 'blog' | 'license' | 'privacy' | 'buy' | 'terms' | 'missing';
export type PageId = FixedPage | `post:${string}`;

const PATHS: Record<FixedPage, Record<Lang, string>> = {
  home: { en: '', pl: 'pl/' },
  product: { en: 'product.html', pl: 'pl/produkt.html' },
  functions: { en: 'features.html', pl: 'pl/funkcje.html' },
  blog: { en: 'blog/', pl: 'pl/blog/' },
  license: { en: 'license.html', pl: 'pl/licencja.html' },
  privacy: { en: 'privacy.html', pl: 'pl/prywatnosc.html' },
  // only in a build with a shop (shop.ts); src/Shop/ShopOptions.cs knows the first one
  buy: { en: 'buy.html', pl: 'pl/kup.html' },
  terms: { en: 'terms.html', pl: 'pl/regulamin.html' },
  // one file for every missing address, so it speaks both languages
  missing: { en: '404.html', pl: '404.html' },
};

/** Address of a page from the site root, without a leading slash. */
export const pathOf = (page: FixedPage, lang: Lang): string => PATHS[page][lang];
export const postPath = (slug: string, lang: Lang): string => `${PATHS.blog[lang]}${slug}.html`;

/** The page being shown. `other` is its address in the other language, from the site root. */
export type Page = { page: PageId; lang: Lang; root: string; other: string };

/**
 * Where a visitor should be instead of the page they opened, or null.
 * `?lang=` always wins; it keeps older links working. Without it only the English
 * front page may move somebody: to Polish when they chose it here before, or when
 * they never chose and their browser prefers Polish.
 */
export function redirectFor(now: Page, search: string, hash: string, saved: string | null, browser: string): string | null {
  if (now.page === 'missing') return null;
  const there = `${now.root}${now.other}${hash}`;
  const asked = new URLSearchParams(search).get('lang');
  if (asked === 'pl' || asked === 'en') return asked === now.lang ? null : there;
  if (now.page !== 'home' || now.lang !== 'en') return null;
  return (saved ?? (browser.toLowerCase().startsWith('pl') ? 'pl' : 'en')) === 'pl' ? there : null;
}
