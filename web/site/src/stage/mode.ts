// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// How the front page shows its pictures: 'live' (drawn in 3D as the page is
// scrolled), 'still' (one picture per scene: reduced motion, very low windows,
// saved data, no graphics card or one that cannot keep up) or 'wait' (live is
// on its way). The sections lay themselves out by it (html[data-stage]).
import { useSyncExternalStore } from 'react';
import { MQ } from '../motion/mq';

export type Mode = 'wait' | 'live' | 'still';
const page = typeof document === 'undefined' ? null : document.documentElement;
const saves = () => (navigator as Navigator & { connection?: { saveData?: boolean } }).connection?.saveData === true;
const wanted = () => window.matchMedia(MQ.full).matches && !saves();

const subs = new Set<() => void>();
let mode: Mode = page && wanted() ? 'wait' : 'still', failed = false;
if (page) {
  page.dataset.stage = mode;
  window.matchMedia(MQ.full).addEventListener('change', () => setMode(!failed && wanted() ? 'wait' : 'still'));
}

export function setMode(m: Mode) {
  if (m === mode) return;
  mode = m; if (page) page.dataset.stage = m;
  subs.forEach((f) => f());
}
/** This browser or machine cannot show the live pictures: stay with the still ones. */
export function giveUp() { failed = true; setMode('still'); }
export const useMode = () => useSyncExternalStore((f) => { subs.add(f); return () => { subs.delete(f); }; }, () => mode, () => 'still' as Mode);
