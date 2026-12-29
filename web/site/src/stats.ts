// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Visit statistics (docs/109). Nothing is sent before the visitor agrees in the
// consent window (components/Consent.tsx), and nothing after they change their mind.
// Visits go to our own Umami server through its documented address
// `POST /api/send`; no script of Umami or of anyone else is loaded, and no cookie or
// identifier is stored in the browser. A build without STATS_URL and STATS_ID
// has no statistics and therefore no consent window.
import { useSyncExternalStore } from 'react';
import { AGREEMENTS_URL, INSTALL_GUIDE_URL, LEGAL_URL, RELEASES_URL, REPO_URL } from './links';

/** Set by vite.config.ts from the environment of the build; empty strings mean no statistics. */
const URL_BASE: string = import.meta.env.STATS_URL ?? '', SITE_ID: string = import.meta.env.STATS_ID ?? '';
export const HAS_STATS = URL_BASE !== '' && SITE_ID !== '';

// ---- the choice -------------------------------------------------------------
export type Choice = 'yes' | 'no';
const CONSENT_KEY = 'aftory.consent';
/** After this many days the answer is forgotten and the window asks again. */
export const ASK_AGAIN_DAYS = 180;

export const writeChoice = (c: Choice, now: Date) => `${c} ${now.toISOString().slice(0, 10)}`;
/** The stored answer, or null when there is none, it is too old or cannot be read. */
export function readChoice(raw: string | null, now: Date): Choice | null {
  const m = /^(yes|no) (\d{4}-\d{2}-\d{2})$/.exec(raw ?? '');
  const age = m ? (now.getTime() - Date.parse(m[2]!)) / 86_400_000 : NaN;
  return age >= 0 && age < ASK_AGAIN_DAYS ? (m![1] as Choice) : null;
}

/** `open`: the window is shown, because there is no answer yet or the visitor opened it in the footer. */
type State = { choice: Choice | null; open: boolean };
let state: State = { choice: null, open: false };
const subs = new Set<() => void>();
const set = (s: State) => { state = s; subs.forEach((f) => f()); };
const OFF: State = { choice: null, open: false };
export const useConsent = (): State => useSyncExternalStore((f) => { subs.add(f); return () => { subs.delete(f); }; }, () => state, () => OFF);

export function choose(choice: Choice): void {
  try { window.localStorage.setItem(CONSENT_KEY, writeChoice(choice, new Date())); } catch { /* storage blocked: the answer lasts until the page is left */ }
  const before = state.choice;
  set({ choice, open: false });
  if (choice === 'yes' && before !== 'yes') start();
  if (choice === 'no') stop();
}
export const openConsent = (): void => set({ ...state, open: true });
export const closeConsent = (): void => set({ ...state, open: false });

// ---- what is sent -----------------------------------------------------------
const UTM = ['utm_source', 'utm_medium', 'utm_campaign', 'utm_content', 'utm_term'];
/** Carries where a visitor came from over the jump to their language, which would otherwise hide it. */
const FROM = 'from';

const otherSite = (referrer: string, host: string): string | null => {
  try { const u = new URL(referrer); return u.host && u.host !== host && /^https?:$/.test(u.protocol) ? u.origin : null; } catch { return null; }
};

/** The address of the other language with the campaign and the source of the visit added. */
export function withSource(target: string, search: string, referrer: string, host: string): string {
  const q = new URLSearchParams(), old = new URLSearchParams(search);
  for (const k of UTM) { const v = old.get(k); if (v) q.set(k, v); }
  const from = otherSite(referrer, host);
  if (from) q.set(FROM, new URL(from).host);
  if (!q.size) return target;
  const [path, hash] = target.split('#');
  return `${path}?${q}${hash === undefined ? '' : `#${hash}`}`;
}

/** The page as it is reported: the path and the campaign, never the rest of the address. */
export function visitOf(path: string, search: string, referrer: string, host: string): { url: string; referrer: string } {
  const q = new URLSearchParams(search), kept = new URLSearchParams();
  for (const k of UTM) { const v = q.get(k); if (v) kept.set(k, v.slice(0, 200)); }
  const from = q.get(FROM);
  return {
    url: kept.size ? `${path}?${kept}` : path,
    referrer: from && /^[a-z0-9.:-]{1,253}$/i.test(from) ? `https://${from}` : otherSite(referrer, host) ?? '',
  };
}

type Data = Record<string, string | number>;
/** The event for a click on a link, or null for links inside the site. */
export function clickOf(href: string, siteHost: string): [string, Data?] | null {
  let u: URL;
  try { u = new URL(href); } catch { return null; }
  if (u.protocol === 'mailto:') return ['contact-email'];
  if (!/^https?:$/.test(u.protocol)) return null;
  if (u.host === siteHost) return /(^|\/)demo\/$/.test(u.pathname) ? ['demo', { screen: u.hash.replace(/^#/, '').replace(/[0-9a-f]{8}-[0-9a-f-]{27}/g, 'id') || '/' }] : null;
  const at = (...urls: string[]) => urls.some((x) => u.href === x || u.href.startsWith(`${x}/`));
  if (at(RELEASES_URL)) return ['download'];
  if (at(...Object.values(INSTALL_GUIDE_URL))) return ['install-guide'];
  if (at(AGREEMENTS_URL, ...Object.values(LEGAL_URL).flatMap((l) => Object.values(l)))) return ['agreements', { file: u.pathname.split('/').pop()! }];
  if (at(REPO_URL)) return ['repository', { path: u.pathname.slice(new URL(REPO_URL).pathname.length) || '/' }];
  return ['outbound', { host: u.host }];
}

/** Read once on arrival, because the address is then cleaned of `from`. */
let visit: { url: string; referrer: string } | null = null;
function arrive(): { url: string; referrer: string } {
  if (visit) return visit;
  const { pathname, search, host, hash } = window.location;
  visit = visitOf(pathname, search, document.referrer, host);
  const q = new URLSearchParams(search);
  if (q.has(FROM)) {
    q.delete(FROM);
    window.history.replaceState(window.history.state, '', `${pathname}${q.size ? `?${q}` : ''}${hash}`);
  }
  return visit;
}

function send(name?: string, data?: Data): void {
  if (!HAS_STATS || state.choice !== 'yes') return;
  const { hostname } = window.location;
  const payload = {
    website: SITE_ID, hostname, language: navigator.language, screen: `${window.screen.width}x${window.screen.height}`, title: document.title,
    ...arrive(), ...(name && { name }), ...(data && { data }),
  };
  // keepalive: a click that leaves the page is still counted
  void fetch(`${URL_BASE}/api/send`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ type: 'event', payload }), keepalive: true, credentials: 'omit', referrerPolicy: 'no-referrer' }).catch(() => { /* the statistics are down or blocked: the site does not need them */ });
}
/** Counts something the visitor did. Does nothing without consent, so it can be called anywhere. */
export const track = (name: string, data?: Data): void => send(name, data);

let later = 0;
/** For sliders: counts only the value the visitor stopped at. */
export function trackLater(name: string, data: Data): void {
  window.clearTimeout(later);
  later = window.setTimeout(() => send(name, data), 1500);
}

// ---- watching the page ------------------------------------------------------
/** A section counts as seen after it has held the middle of the window this long. */
const SEEN_MS = 1500;
let ends: (() => void)[] = [];
const stop = () => { ends.forEach((f) => f()); ends = []; };

function start(): void {
  stop();
  send();
  const gone = new AbortController();
  const on = (target: EventTarget, type: string, f: (e: Event) => void) => target.addEventListener(type, f, { capture: true, passive: true, signal: gone.signal });
  const click = (e: Event) => {
    if ((e as MouseEvent).button > 1) return;
    const a = e.target instanceof Element ? e.target.closest('a[href]') : null;
    const found = a instanceof HTMLAnchorElement ? clickOf(a.href, window.location.host) : null;
    if (found) send(...found);
  };
  on(document, 'click', click);
  on(document, 'auxclick', click);
  // a question opened in the FAQ
  on(document, 'toggle', (e) => {
    const d = e.target;
    if (d instanceof HTMLDetailsElement && d.open) send('question', { question: d.querySelector('summary')?.textContent ?? '' });
  });
  // back and forward show a page kept in memory without loading it again
  on(window, 'pageshow', (e) => { if ((e as PageTransitionEvent).persisted) send(); });
  ends.push(() => gone.abort());

  const timers = new Map<Element, number>();
  const io = new IntersectionObserver((es) => es.forEach((e) => {
    window.clearTimeout(timers.get(e.target));
    if (!e.isIntersecting) return;
    timers.set(e.target, window.setTimeout(() => {
      io.unobserve(e.target);
      send('section', { section: e.target.id });
    }, SEEN_MS));
  }), { rootMargin: '-50% 0px -50% 0px' });
  document.querySelectorAll('main section[id]').forEach((s) => io.observe(s));
  // the end of an article only has to come into view
  const end = new IntersectionObserver((es) => { if (es.some((e) => e.isIntersecting)) { end.disconnect(); send('article-end'); } });
  document.querySelectorAll('.art__ask').forEach((s) => end.observe(s));
  ends.push(() => { io.disconnect(); end.disconnect(); timers.forEach((t) => window.clearTimeout(t)); });
}

let begun = false;
/** Called once the page stands: reads the earlier answer and starts counting if it was yes. */
export function beginStats(): void {
  if (!HAS_STATS || begun) return;
  begun = true;
  arrive();
  let raw: string | null = null;
  try { raw = window.localStorage.getItem(CONSENT_KEY); } catch { /* storage blocked */ }
  let choice = readChoice(raw, new Date());
  // a browser that already says "do not track me" has answered; the window can still be opened in the footer
  const nav = navigator as Navigator & { globalPrivacyControl?: boolean };
  if (!choice && (nav.globalPrivacyControl === true || nav.doNotTrack === '1')) choice = 'no';
  set({ choice, open: choice === null });
  if (choice === 'yes') start();
}
