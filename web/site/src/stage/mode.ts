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
/** Everything is drawn into buffers of the engine's own; the page only gets the finished picture. */
const GL: WebGLContextAttributes = { alpha: false, antialias: false, depth: false, stencil: false, powerPreference: 'high-performance', failIfMajorPerformanceCaveat: true };
/** Drawn by the processor, as in a virtual machine or a remote desktop, the live picture would be a slide show. */
const SOFT = /swiftshader|llvmpipe|softpipe|software|basic render/i;
/** The graphics card, or null where there is none; asked for before the 3D code is fetched. */
export function graphics(canvas: HTMLCanvasElement) {
  const gl = canvas.getContext('webgl2', GL);
  if (!gl || (import.meta.env.DEV && 'stageTier' in globalThis)) return gl;
  // Firefox names the card at once, the others only through the extension
  let card = String(gl.getParameter(gl.RENDERER));
  if (/^webkit/i.test(card)) { const x = gl.getExtension('WEBGL_debug_renderer_info'); if (x) card = String(gl.getParameter(x.UNMASKED_RENDERER_WEBGL)); }
  return SOFT.test(card) ? null : gl;
}
export const useMode = () => useSyncExternalStore((f) => { subs.add(f); return () => { subs.delete(f); }; }, () => mode, () => 'still' as Mode);
