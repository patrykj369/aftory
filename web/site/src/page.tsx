// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The page being shown: which one, in which language and how far below the site
// root. The build writes it into <html lang data-page data-root data-other>.
import { createContext, useContext } from 'react';
import type { Lang } from './i18n';
import { HAS_STATS, withSource } from './stats';
import { useLight } from './theme';
import { pathOf, redirectFor, type FixedPage, type Page, type PageId } from './routes';

const Ctx = createContext<Page>({ page: 'home', lang: 'en', root: './', other: 'pl/' });
export const PageProvider = Ctx.Provider;

export function usePage() {
  const p = useContext(Ctx);
  const light = useLight();
  return {
    ...p,
    /** The browser demo at one of its screens, in the language and theme of this page. */
    demo: (address = '/') => `${p.root}demo/?lang=${p.lang}&theme=${light ? 'light' : 'dark'}#${address}`,
    /** Link to a page in the current language; a section of the same page stays a plain #hash. */
    to: (page: FixedPage, hash = '') => (page === p.page && hash ? hash : `${p.root}${pathOf(page, p.lang)}${hash}`),
  };
}

const LANG_KEY = 'aftory-lang';
/** Kept only when the visitor picks a language with the switch. */
export function saveLang(lang: Lang): void {
  try { window.localStorage.setItem(LANG_KEY, lang); } catch { /* storage blocked: the address still names the language */ }
}

export function currentPage(): Page {
  const d = document.documentElement;
  return { page: (d.dataset.page ?? 'home') as PageId, lang: d.lang === 'pl' ? 'pl' : 'en', root: d.dataset.root ?? './', other: d.dataset.other ?? 'pl/' };
}

/** Sends the visitor to the page in their language; true when the browser is leaving. */
export function moveToLanguage(now: Page): boolean {
  let saved: string | null = null;
  try { saved = window.localStorage.getItem(LANG_KEY); } catch { /* storage blocked */ }
  const { search, hash } = window.location;
  const target = redirectFor(now, search, hash, saved, navigator.language ?? '');
  if (target === null) return false;
  window.location.replace(HAS_STATS ? withSource(target, search, document.referrer, window.location.host) : target);
  return true;
}
