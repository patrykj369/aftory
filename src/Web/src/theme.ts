// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Light and dark theme (PSCP-138, docs/63 §13). The page follows the system until the person chooses; the choice stays in
// this browser under the same key as on the public site. Colours live in styles.css: light-dark() picks one of each pair.
import { useSyncExternalStore } from 'react';

export const themes = ['system', 'light', 'dark'] as const;
export type Theme = (typeof themes)[number];

const STORAGE_KEY = 'aftory.theme';
const listeners = new Set<() => void>();
let stores = true;
let current: Theme = 'system';

const known = (value: string | null): Theme => themes.find((x) => x === value) ?? 'system';

function show(theme: Theme) {
  current = theme;
  if (theme === 'system') delete document.documentElement.dataset.theme;
  else document.documentElement.dataset.theme = theme;
  listeners.forEach((l) => l());
}

/** Shows the kept choice; called once before the first render. */
export function startTheme() {
  stores = true;
  let kept: string | null = null;
  try {
    kept = window.localStorage.getItem(STORAGE_KEY);
  } catch {
    // Storage can be blocked; the page then follows the system.
  }
  show(known(kept));
}

/** The browser demo (PSCP-127) stores nothing: it starts from what the website's link asks for and forgets the rest. */
export function startThemeInPage(asked: string | null) {
  stores = false;
  show(known(asked));
}

export function setTheme(theme: Theme) {
  show(theme);
  if (!stores) return;
  try {
    if (theme === 'system') window.localStorage.removeItem(STORAGE_KEY);
    else window.localStorage.setItem(STORAGE_KEY, theme);
  } catch {
    // The choice then lasts until the page is closed.
  }
}

const systemIsLight = () => window.matchMedia?.('(prefers-color-scheme: light)').matches ?? false;

function subscribe(listener: () => void) {
  const query = window.matchMedia?.('(prefers-color-scheme: light)');
  listeners.add(listener);
  query?.addEventListener?.('change', listener);
  return () => {
    listeners.delete(listener);
    query?.removeEventListener?.('change', listener);
  };
}

/** The person's choice and what it comes to on this computer. */
export function useTheme(): { theme: Theme; light: boolean } {
  const theme = useSyncExternalStore(subscribe, () => current);
  const light = useSyncExternalStore(subscribe, () => (current === 'system' ? systemIsLight() : current === 'light'));
  return { theme, light };
}
