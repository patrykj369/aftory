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
/** This browser or machine cannot show the live pictures: stay with the still ones. The reason stays readable in
 *  the page (html[data-why]), so that it can be asked for where it happened. */
export function giveUp(why: string) { failed = true; if (page) page.dataset.why = why; setMode('still'); }
/** Everything is drawn into buffers of the engine's own; the page only gets the finished picture. */
const GL: WebGLContextAttributes = { alpha: false, antialias: false, depth: false, stencil: false, powerPreference: 'high-performance', failIfMajorPerformanceCaveat: true };
/** Drawn by the processor, as in a virtual machine or a remote desktop, the live picture would be a slide show. */
const SOFT = /swiftshader|llvmpipe|softpipe|software|basic render/i;
/** The name of the graphics card: Firefox gives it at once, the others only through the extension. */
function cardOf(gl: WebGL2RenderingContext) {
  const name = String(gl.getParameter(gl.RENDERER));
  if (!/^webkit/i.test(name)) return name;
  const x = gl.getExtension('WEBGL_debug_renderer_info');
  return x ? String(gl.getParameter(x.UNMASKED_RENDERER_WEBGL)) : name;
}
/** The graphics card, or null where there is none; asked for before the 3D code is fetched. */
export function graphics(canvas: HTMLCanvasElement) {
  const gl = canvas.getContext('webgl2', GL);
  if (!gl || (import.meta.env.DEV && 'stageTier' in globalThis)) return gl;
  return SOFT.test(cardOf(gl)) ? null : gl;
}
/** The quality to begin with (engine.ts, TIERS): a card that has just been woken up answers too slowly to be
 *  measured, so its name decides, and what it then really does corrects the choice. */
export function guess(gl: WebGL2RenderingContext) {
  const card = cardOf(gl);
  if (/\b(rtx|quadro|tesla|arc)\b|gtx 1[06]|radeon (rx|pro w)|apple m\d/i.test(card)) return 3;
  if (/nvidia|geforce|radeon|apple gpu/i.test(card)) return 2;
  return /intel|microsoft|llvm|mali-(4|t|g3|g5)|adreno \(tm\) [3-5]/i.test(card) ? 0 : 1;
}
export const useMode = () => useSyncExternalStore((f) => { subs.add(f); return () => { subs.delete(f); }; }, () => mode, () => 'still' as Mode);
