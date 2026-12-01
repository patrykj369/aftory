// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The scene director: one scroll listener, one resize listener, one pointer
// listener and one requestAnimationFrame loop for every animated scene.
//
// Scenes register their section. The director tracks which ones are near the
// viewport (they may load and decode frames) and which are on screen (they get
// a frame callback on every animation frame in which the page scrolled or the
// window changed). Measuring happens for all on-screen scenes first, then the
// callbacks write, so one frame never interleaves layout reads and writes.
// Scenes far from the viewport get `near(false)` and drop their decoded
// frames, so memory stays bounded however long the page is.
//
// The pointer is shared the same way: one listener, smoothed with a critically
// damped spring, clamped to [-1, 1] on both axes and returned to neutral when
// it leaves the window. Consumers read `pointer()` inside their own frame
// callback or subscribe with `onPointer` (called only while it moves). Touch
// input, coarse pointers and reduced motion leave it at neutral.

export interface SceneClient {
  /** the element whose scroll range drives the scene (usually the tall section) */
  el: HTMLElement;
  /** progress 0..1 through the pinned range, called on screen when anything changed */
  frame(p: number, force: boolean): void;
  /** near the viewport (load) or far from it (release) */
  near?(on: boolean): void;
  name?: string;
}

interface Entry { c: SceneClient; near: boolean; visible: boolean }

const entries = new Set<Entry>();
let raf = 0;
let force = false;
let ioNear: IntersectionObserver | null = null;
let ioVis: IntersectionObserver | null = null;
const byEl = new Map<Element, Entry>();

const progress = (r: DOMRect, vh: number) => {
  const span = r.height - vh;
  return span > 0 ? Math.min(1, Math.max(0, -r.top / span)) : r.top < 0 ? 1 : 0;
};

function tick() {
  raf = 0;
  const f = force;
  force = false;
  const vh = window.innerHeight;
  // reads
  const todo: [Entry, number][] = [];
  for (const e of entries) if (e.visible) todo.push([e, progress(e.c.el.getBoundingClientRect(), vh)]);
  // writes
  let best: [string, number] = ['', 0];
  for (const [e, p] of todo) {
    e.c.frame(p, f);
    const r = e.c.el.getBoundingClientRect();
    const seen = Math.max(0, Math.min(r.bottom, vh) - Math.max(r.top, 0));
    if (e.c.name && seen > best[1]) best = [e.c.name, seen];
  }
  if (best[0] && document.documentElement.dataset.scene !== best[0]) document.documentElement.dataset.scene = best[0];
  tickPointer();
}

export function request(forceAll = false) {
  if (forceAll) force = true;
  if (!raf) raf = requestAnimationFrame(tick);
}

const onScroll = () => request();
const onResize = () => request(true);

function ensure() {
  if (ioNear) return;
  ioNear = new IntersectionObserver((es) => {
    for (const x of es) {
      const e = byEl.get(x.target);
      if (!e || e.near === x.isIntersecting) continue;
      e.near = x.isIntersecting;
      e.c.near?.(e.near);
    }
  }, { rootMargin: '150% 0px 150% 0px' });
  ioVis = new IntersectionObserver((es) => {
    for (const x of es) {
      const e = byEl.get(x.target);
      if (!e) continue;
      e.visible = x.isIntersecting;
    }
    request(true);
  }, { rootMargin: '10% 0px 10% 0px' });
  window.addEventListener('scroll', onScroll, { passive: true });
  window.addEventListener('resize', onResize, { passive: true });
  window.addEventListener('pageshow', onResize);
}

export function register(c: SceneClient) {
  ensure();
  const e: Entry = { c, near: false, visible: false };
  entries.add(e);
  byEl.set(c.el, e);
  ioNear!.observe(c.el);
  ioVis!.observe(c.el);
  return () => {
    ioNear?.unobserve(c.el); ioVis?.unobserve(c.el);
    entries.delete(e); byEl.delete(c.el);
    if (e.near) c.near?.(false);
  };
}

// ---------------------------------------------------------------- pointer
const ptr = { tx: 0, ty: 0, x: 0, y: 0, vx: 0, vy: 0, last: 0, on: false, moving: false };
const subs = new Set<(x: number, y: number) => void>();
let pRaf = 0;
let pEnabled: boolean | null = null;

const canPoint = () => {
  if (pEnabled === null) {
    const fine = window.matchMedia('(hover: hover) and (pointer: fine)');
    const calm = window.matchMedia('(prefers-reduced-motion: reduce)');
    const upd = () => { pEnabled = fine.matches && !calm.matches; if (!pEnabled) { ptr.tx = ptr.ty = 0; } };
    upd();
    fine.addEventListener('change', upd); calm.addEventListener('change', upd);
  }
  return pEnabled;
};

function tickPointer(now = performance.now()) {
  if (!ptr.moving) return;
  const dt = Math.min(0.05, (now - (ptr.last || now)) / 1000) || 1 / 60;
  ptr.last = now;
  // spring tuned to settle in ~300 ms without overshoot you could see
  const k = 70, c = 2 * Math.sqrt(k) * 0.95;
  ptr.vx += ((ptr.tx - ptr.x) * k - ptr.vx * c) * dt;
  ptr.vy += ((ptr.ty - ptr.y) * k - ptr.vy * c) * dt;
  ptr.x += ptr.vx * dt; ptr.y += ptr.vy * dt;
  for (const f of subs) f(ptr.x, ptr.y);
  if (Math.abs(ptr.tx - ptr.x) + Math.abs(ptr.ty - ptr.y) + Math.abs(ptr.vx) + Math.abs(ptr.vy) < 0.001) {
    ptr.x = ptr.tx; ptr.y = ptr.ty; ptr.vx = ptr.vy = 0; ptr.moving = false; ptr.last = 0;
    for (const f of subs) f(ptr.x, ptr.y);
  }
}
function pLoop(now: number) {
  pRaf = 0;
  tickPointer(now);
  if (ptr.moving) pRaf = requestAnimationFrame(pLoop);
}
const kickPointer = () => { ptr.moving = true; if (!pRaf) pRaf = requestAnimationFrame(pLoop); };
const clamp1 = (v: number) => Math.max(-1, Math.min(1, v));
const onMove = (e: PointerEvent) => {
  if (e.pointerType !== 'mouse' || !canPoint()) return;
  ptr.tx = clamp1((e.clientX / window.innerWidth) * 2 - 1);
  ptr.ty = clamp1((e.clientY / window.innerHeight) * 2 - 1);
  kickPointer();
};
const onLeave = (e: PointerEvent | MouseEvent) => {
  if ((e as MouseEvent).relatedTarget) return;
  ptr.tx = 0; ptr.ty = 0; kickPointer();
};

/** Smoothed pointer in [-1, 1] (0, 0 = centre or neutral). */
export const pointer = (): readonly [number, number] => [ptr.x, ptr.y];

/** Called with the smoothed pointer while it moves; returns an unsubscribe. */
export function onPointer(f: (x: number, y: number) => void) {
  if (!ptr.on) {
    ptr.on = true;
    window.addEventListener('pointermove', onMove, { passive: true });
    document.addEventListener('pointerout', onLeave as EventListener, { passive: true });
    window.addEventListener('blur', () => { ptr.tx = ptr.ty = 0; kickPointer(); });
  }
  subs.add(f);
  return () => { subs.delete(f); };
}
