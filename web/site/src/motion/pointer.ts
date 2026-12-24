// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The visitor's pointer, once for the whole page: one listener, smoothed with a
// critically damped spring, −1..1 on both axes and back to the middle when it
// leaves the window. Runs only while it moves. Touch, coarse pointers and
// reduced motion leave it in the middle.
const p = { tx: 0, ty: 0, x: 0, y: 0, vx: 0, vy: 0, last: 0, raf: 0, on: false };
const subs = new Set<(x: number, y: number) => void>();
const allowed = () => window.matchMedia('(hover: hover) and (pointer: fine) and (prefers-reduced-motion: no-preference)').matches;
const unit = (v: number) => Math.max(-1, Math.min(1, v));

function step(now: number) {
  const dt = Math.min(0.05, (now - (p.last || now)) / 1000) || 1 / 60, k = 70, c = 2 * Math.sqrt(k);
  p.last = now;
  p.vx += ((p.tx - p.x) * k - p.vx * c) * dt; p.vy += ((p.ty - p.y) * k - p.vy * c) * dt;
  p.x += p.vx * dt; p.y += p.vy * dt;
  const still = Math.abs(p.tx - p.x) + Math.abs(p.ty - p.y) + Math.abs(p.vx) + Math.abs(p.vy) < 0.001;
  if (still) { p.x = p.tx; p.y = p.ty; p.vx = p.vy = p.last = 0; }
  subs.forEach((f) => f(p.x, p.y));
  p.raf = still ? 0 : requestAnimationFrame(step);
}
function aim(x: number, y: number) { p.tx = unit(x); p.ty = unit(y); if (!p.raf) p.raf = requestAnimationFrame(step); }

/** Calls `f` with the smoothed pointer while it moves; returns the way out. */
export function onPointer(f: (x: number, y: number) => void) {
  if (!p.on) {
    p.on = true;
    window.addEventListener('pointermove', (e) => { if (e.pointerType === 'mouse' && allowed()) aim((e.clientX / window.innerWidth) * 2 - 1, (e.clientY / window.innerHeight) * 2 - 1); }, { passive: true });
    document.addEventListener('pointerout', (e) => { if (!e.relatedTarget) aim(0, 0); }, { passive: true });
    window.addEventListener('blur', () => aim(0, 0));
  }
  subs.add(f);
  return () => { subs.delete(f); };
}
