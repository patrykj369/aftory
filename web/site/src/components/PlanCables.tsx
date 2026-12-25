// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The cables between the checks and the gaps of the planner. A thin line shows
// every gap a check could cover; when the plan chooses the check, light runs
// from its socket to those gaps and keeps running, and it leaves the same way
// when the check is dropped. One canvas between the two lists, drawn only while
// it can be seen. The lists beside it say the same in words.
import { useEffect, useRef } from 'react';
import { useLight } from '../theme';

export interface Link { from: number; to: number; on: boolean; out: boolean }
interface Cable { x: Float32Array; y: Float32Array; head: number; tail: number }

const STEPS = 40, GROW = 0.75, LEAVE = 0.5;   // points of a cable, seconds the light needs to arrive and to leave
const soft = (k: number) => k * k * (3 - 2 * k);

export default function PlanCables({ links, hot }: { links: readonly Link[]; hot: number | null }) {
  const ref = useRef<HTMLCanvasElement | null>(null);
  const now = useRef({ links, hot });
  const wake = useRef<() => void>(() => {});
  now.current = { links, hot };
  const light = useLight();

  useEffect(() => {
    const cv = ref.current, g = cv?.getContext('2d'), board = cv?.parentElement;
    if (!cv || !g || !board) return;
    const still = window.matchMedia('(prefers-reduced-motion: reduce)');
    let cables: Cable[] = [], w = 0, h = 0, k = 1, raf = 0, last = 0, t = 0, seen = false, core: CanvasGradient | string = '#80b5ff';

    /** Where the sockets are, in pixels of the canvas; offsets, because the board may be tilted while it comes in. */
    const measure = () => {
      if (!cv.clientWidth) return;
      const dpr = Math.min(2, window.devicePixelRatio || 1), at = (el: HTMLElement) => { let x = el.offsetWidth / 2, y = el.offsetHeight / 2; for (let n: HTMLElement | null = el; n && n !== board; n = n.offsetParent as HTMLElement | null) { x += n.offsetLeft; y += n.offsetTop; } return [(x - cv.offsetLeft) * dpr, (y - cv.offsetTop) * dpr] as const; };
      const ends = (name: string) => Array.from(board.querySelectorAll<HTMLElement>(`[data-plug='${name}']`), at), from = ends('check'), to = ends('gap');
      w = cv.width = Math.round(cv.clientWidth * dpr); h = cv.height = Math.round(cv.clientHeight * dpr); k = dpr;
      const c = g.createLinearGradient(0, 0, w, 0); c.addColorStop(0, light ? '#1d56c9' : '#3b78f0'); c.addColorStop(1, light ? '#4a88f7' : '#9cc6ff'); core = c;
      cables = now.current.links.map((l, i) => {
        const [x0, y0] = from[l.from] ?? [0, 0], [x1, y1] = to[l.to] ?? [0, 0], x = new Float32Array(STEPS + 1), y = new Float32Array(STEPS + 1), bend = (x1 - x0) * 0.52;
        for (let s = 0; s <= STEPS; s++) { const u = s / STEPS, v = 1 - u, a = v * v * v, b = 3 * v * v * u, d = 3 * v * u * u, e = u * u * u; x[s] = a * x0 + b * (x0 + bend) + d * (x1 - bend) + e * x1; y[s] = a * y0 + b * y0 + d * y1 + e * y1; }
        return { x, y, head: cables[i]?.head ?? 0, tail: cables[i]?.tail ?? 0 };
      });
      wake.current();
    };
    const line = (c: Cable, from: number, to: number) => {
      const a = from * STEPS, b = to * STEPS, i0 = Math.floor(a), p = (f: number) => { const i = Math.min(STEPS - 1, Math.floor(f)), q = f - i; return [c.x[i]! + (c.x[i + 1]! - c.x[i]!) * q, c.y[i]! + (c.y[i + 1]! - c.y[i]!) * q] as const; };
      g.beginPath(); g.moveTo(...p(a)); for (let i = i0 + 1; i < b; i++) g.lineTo(c.x[i]!, c.y[i]!); g.lineTo(...p(b));
    };
    const draw = (ms: number) => {
      raf = 0;
      const dt = Math.min(0.05, last ? (ms - last) / 1000 : 0.016), calm = still.matches, { links: L, hot: over } = now.current; last = ms; t += dt;
      g.globalCompositeOperation = 'source-over'; g.globalAlpha = 1; g.clearRect(0, 0, w, h); g.lineCap = 'round'; g.lineJoin = 'round';
      let busy = false;
      g.lineWidth = k; g.strokeStyle = light ? '#4a5b78' : '#a3b1c7';
      cables.forEach((c, i) => { const l = L[i]!; g.globalAlpha = l.out ? 0.05 : over === l.from ? 0.5 : 0.15; line(c, 0, 1); g.stroke(); });
      g.globalCompositeOperation = light ? 'source-over' : 'lighter';
      cables.forEach((c, i) => {
        const l = L[i]!;
        if (l.on) { if (c.tail) c.head = c.tail = 0; c.head = calm ? 1 : Math.min(1, c.head + dt / GROW); } else if (c.head) { c.tail = calm ? 1 : Math.min(1, c.tail + dt / LEAVE); if (c.tail === 1) c.head = c.tail = 0; }
        if (!c.head) return;
        const a = soft(c.tail), b = soft(c.head); busy = true;
        if (b - a < 0.002) return;
        g.strokeStyle = core; line(c, a, b);
        g.globalAlpha = 0.07; g.lineWidth = 13 * k; g.stroke(); g.globalAlpha = 0.16; g.lineWidth = 5.5 * k; g.stroke(); g.globalAlpha = 0.95; g.lineWidth = 1.7 * k; g.stroke();
        if (calm) return;
        // a light runs along; while the cable is still growing it is its end
        const at = c.head < 1 ? b : (t * 0.34 + i * 0.382) % 1.35, len = 0.16; g.strokeStyle = light ? '#0c2f7d' : '#eaf3ff';
        for (let s = 0; s < 7; s++) { const e = at - (s / 7) * len, f = e - len / 7; if (e <= a || f >= b) continue; line(c, Math.max(a, f), Math.min(b, e)); g.globalAlpha = 0.85 * (1 - s / 7) ** 1.6; g.lineWidth = (2.6 - s * 0.16) * k; g.stroke(); }
      });
      if (busy && seen && !calm) raf = requestAnimationFrame(draw); else last = 0;
    };
    wake.current = () => { if (!raf && w && (seen || still.matches)) raf = requestAnimationFrame(draw); };
    const ro = new ResizeObserver(measure); ro.observe(board);
    const io = new IntersectionObserver(([e]) => { seen = !!e?.isIntersecting; wake.current(); }, { rootMargin: '60px' }); io.observe(cv);
    still.addEventListener('change', wake.current);
    return () => { ro.disconnect(); io.disconnect(); cancelAnimationFrame(raf); still.removeEventListener('change', wake.current); wake.current = () => {}; };
  }, [light]);

  useEffect(() => { wake.current(); }, [links, hot]);

  return <canvas ref={ref} className="plan__cables" aria-hidden="true" />;
}
