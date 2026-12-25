// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Light and dark theme, the same two as in the application (docs/63 §13). public/theme.js has already named the theme in
// <html data-theme>; here it is switched and followed. A choice is kept only while it differs from the system's.
import { useSyncExternalStore } from 'react';

const THEME_KEY = 'aftory.theme';
const page = typeof document === 'undefined' ? null : document.documentElement;
const system = page ? window.matchMedia('(prefers-color-scheme: light)') : null;
const subs = new Set<() => void>();

const isLight = () => page?.dataset.theme === 'light';
function show(light: boolean) {
  if (!page) return;
  page.dataset.theme = light ? 'light' : 'dark';
  subs.forEach((f) => f());
}
function chosen(): boolean {
  try { return window.localStorage.getItem(THEME_KEY) !== null; } catch { return false; }
}
system?.addEventListener('change', () => { if (!chosen()) show(system.matches); });

export function switchTheme(): void {
  const light = !isLight();
  try {
    if (light === system?.matches) window.localStorage.removeItem(THEME_KEY); else window.localStorage.setItem(THEME_KEY, light ? 'light' : 'dark');
  } catch { /* storage blocked: the choice lasts until the page is left */ }
  show(light);
}

export const useLight = () => useSyncExternalStore((f) => { subs.add(f); return () => { subs.delete(f); }; }, isLight, () => false);
