// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// A band of small squares, one for each thing that is counted: an installation in
// the price list, a minute in the planner. Filled squares are the count, outlined
// ones still fit (in the same price, in the time there is). The light runs along
// the band when the count changes. One canvas; it draws only while something
// moves, so it costs nothing at rest. The slider next to it is the accessible
// control; here a pointer can only pick the same count faster.
import { useEffect, useRef } from 'react';

const OUT = [163, 177, 199] as const, DEEP = [41, 104, 232] as const, LIGHT = [128, 181, 255] as const, HOT = [242, 246, 252] as const;
const mix = (a: readonly number[], b: readonly number[], k: number) => a.map((v, i) => v + (b[i]! - v) * k);
const rgb = (c: readonly number[]) => `rgb(${c.map(Math.round).join(',')})`;
// every colour the band can show, so that drawing a square builds no strings: 16 steps along the band, 12 towards the hot white
const HUES = 16, HEATS = 12;
const FILL = Array.from({ length: HUES }, (_, h) => Array.from({ length: HEATS }, (_, k) => rgb(mix(mix(DEEP, LIGHT, h / (HUES - 1)), HOT, k / (HEATS - 1)))));

const IDLE = rgb(OUT), EDGE = rgb(LIGHT);

/** `cols`: columns on a phone, a tablet and a desktop */
export default function PriceBand({ n, limit, total, cols: [narrow, middle, wide], onPick }: { n: number; limit: number; total: number; cols: readonly [number, number, number]; onPick: (n: number) => void }) {
  const ref = useRef<HTMLCanvasElement | null>(null);
  const goal = useRef({ n, limit });
  const wake = useRef<() => void>(() => {});
  goal.current = { n, limit };

  useEffect(() => {
    const cv = ref.current;
    const g = cv?.getContext('2d');
    if (!cv || !g) return;
    const still = window.matchMedia('(prefers-reduced-motion: reduce)');
    const on = new Float32Array(total);   // 0..1: filled
    const room = new Float32Array(total); // 0..1: outlined, still in the same price
    const heat = new Float32Array(total); // 0..1: the light that has just passed
    let cols = wide, rows = total / wide, w = 0, h = 0, front = Math.min(goal.current.n, total), edge = goal.current.limit;
    const glow = new Float32Array(total); // 0..1: near the pointer, as last drawn
    let raf = 0, seen = false, last = 0, px = -1, py = -1, all = true;

    const size = () => {
      const cw = cv.clientWidth;
      if (!cw) return;
      cols = cw < 520 ? narrow : cw < 860 ? middle : wide;
      rows = total / cols;
      const dpr = Math.min(2, window.devicePixelRatio || 1);
      w = cw * dpr; h = Math.round((cw / cols) * rows * dpr);
      cv.width = Math.round(w); cv.height = h;
      cv.style.aspectRatio = `${cols} / ${rows}`;
      all = true;
      // a resized canvas is empty: draw it once even when it is off screen
      if (!raf) raf = requestAnimationFrame(draw);
    };

    const draw = (now: number) => {
      raf = 0;
      const dt = Math.min(0.05, last ? (now - last) / 1000 : 0.016);
      last = now;
      const target = Math.min(goal.current.n, total), to = goal.current.limit;
      if (still.matches) { front = target; edge = to; }
      else {
        // the front runs quickly over a long way and softly over a short one
        const k = 1 - Math.exp(-dt * 7);
        front += (target - front) * k;
        edge += (to - edge) * k;
        if (Math.abs(target - front) < 0.4) front = target;
        if (Math.abs(to - edge) < 0.4) edge = to;
      }
      let busy = front !== target || edge !== to;
      const a = still.matches ? 1 : 1 - Math.exp(-dt * 11), cool = still.matches ? 0 : Math.exp(-dt * 3.2);
      const cell = w / cols, gap = Math.max(1, cell * 0.2), s = cell - gap, rad = s * 0.22;
      if (all) g.clearRect(0, 0, w, h);
      g.lineWidth = Math.max(1, cell * 0.07);
      for (let i = 0; i < total; i++) {
        // column by column, so the band fills from left to right
        const c = Math.floor(i / rows), r = i % rows;
        const lit = i < front ? 1 : 0, free = !lit && i < edge ? 1 : 0;
        const x = c * cell + gap / 2, y = r * cell + gap / 2;
        const near = px < 0 ? 0 : Math.max(0, 1 - Math.hypot(x + s / 2 - px, y + s / 2 - py) / (cell * 5));
        // only squares that change are drawn again
        if (!all && on[i] === lit && room[i] === free && heat[i] === 0 && Math.fround(near) === glow[i]) continue;
        if (lit && on[i]! < 0.05 && !still.matches) heat[i] = 1;
        on[i]! += (lit - on[i]!) * a;
        room[i]! += (free - room[i]!) * a;
        heat[i]! *= cool;
        glow[i] = near;
        if (Math.abs(lit - on[i]!) > 0.01 || Math.abs(free - room[i]!) > 0.01 || heat[i]! > 0.01) busy = true;
        else { on[i] = lit; room[i] = free; heat[i] = 0; }
        const grow = (1 - on[i]!) * s * 0.12 - heat[i]! * gap * 0.4 - near * gap * 0.3;
        if (!all) g.clearRect(c * cell, r * cell, cell, cell);
        g.beginPath();
        g.roundRect(x + grow, y + grow, s - 2 * grow, s - 2 * grow, rad);
        if (on[i]! < 0.99) {
          g.globalAlpha = (0.09 + near * 0.14) * (1 - on[i]!);
          g.fillStyle = IDLE;
          g.fill();
          if (room[i]! > 0.01) { g.globalAlpha = (0.42 + near * 0.3) * room[i]!; g.strokeStyle = EDGE; g.stroke(); }
        }
        if (on[i]! > 0.01) {
          g.globalAlpha = on[i]!;
          g.fillStyle = FILL[Math.round((c / cols) * (HUES - 1))]![Math.round(Math.min(1, heat[i]! * 0.85 + near * 0.35) * (HEATS - 1))]!;
          g.fill();
        }
      }
      all = false;
      if (busy && seen) raf = requestAnimationFrame(draw);
      else last = 0;
    };
    wake.current = () => { if (!raf && seen && w) raf = requestAnimationFrame(draw); };

    const at = (e: PointerEvent) => { const b = cv.getBoundingClientRect(); px = ((e.clientX - b.left) / b.width) * w; py = ((e.clientY - b.top) / b.height) * h; };
    const move = (e: PointerEvent) => { if (e.pointerType !== 'mouse') return; at(e); wake.current(); };
    const leave = () => { px = py = -1; wake.current(); };
    const pick = (e: PointerEvent) => {
      if (e.pointerType !== 'mouse' || e.button) return;
      at(e);
      const cell = w / cols;
      onPick(Math.min(total, Math.floor(px / cell) * rows + Math.floor(py / cell) + 1));
    };
    cv.addEventListener('pointermove', move);
    cv.addEventListener('pointerleave', leave);
    cv.addEventListener('pointerdown', pick);
    const ro = new ResizeObserver(size);
    ro.observe(cv);
    const io = new IntersectionObserver(([e]) => { seen = !!e?.isIntersecting; wake.current(); }, { rootMargin: '80px' });
    io.observe(cv);
    return () => { ro.disconnect(); io.disconnect(); cancelAnimationFrame(raf); wake.current = () => {}; cv.removeEventListener('pointermove', move); cv.removeEventListener('pointerleave', leave); cv.removeEventListener('pointerdown', pick); };
  }, [onPick, total, narrow, middle, wide]);

  useEffect(() => { wake.current(); }, [n, limit]);

  return <canvas ref={ref} className="pband" aria-hidden="true" />;
}
