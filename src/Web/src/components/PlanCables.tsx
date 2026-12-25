// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useRef } from 'react';
import { useTheme } from '../theme';

export interface Cable {
  /** Index of the row on the left and on the right. */
  from: number;
  to: number;
  on: boolean;
}

type Point = readonly [number, number];
interface Path {
  points: Point[];
  link: Cable;
  head: number;
  tail: number;
}

/** Points of a cable, and the seconds the light needs to arrive and to leave. */
const PIECES = 40;
const GROW = 0.75;
const LEAVE = 0.5;
const soft = (k: number) => k * k * (3 - 2 * k);
const same = (a: Cable, b: Cable) => a.from === b.from && a.to === b.to;

/**
 * The cables of the gap planner, the same as on the public site (PSCP-143). A thin line shows every installation an
 * action can help; when the plan chooses the action, light runs from its socket there and keeps running. One canvas
 * between the two lists, drawn only while it can be seen. The lists beside it say the same in words.
 */
export function PlanCables({ links, hot }: { links: readonly Cable[]; hot: number | null }) {
  const ref = useRef<HTMLCanvasElement | null>(null);
  const latest = useRef({ links, hot });
  const wake = useRef<() => void>(() => undefined);
  const lay = useRef<() => void>(() => undefined);
  const { light } = useTheme();

  useEffect(() => {
    latest.current = { links, hot };
  });

  useEffect(() => {
    const canvas = ref.current;
    const board = canvas?.parentElement;
    if (!canvas || !board || typeof ResizeObserver === 'undefined' || typeof IntersectionObserver === 'undefined') return;
    const g = canvas.getContext('2d');
    if (!g) return;
    const still = window.matchMedia('(prefers-reduced-motion: reduce)');
    let cables: Path[] = [];
    let width = 0;
    let height = 0;
    let scale = 1;
    let frame = 0;
    let last = 0;
    let clock = 0;
    let seen = false;
    let glow: CanvasGradient | string = '#80b5ff';

    const measure = () => {
      if (!canvas.clientWidth) return;
      scale = Math.min(2, window.devicePixelRatio || 1);
      const box = canvas.getBoundingClientRect();
      const ends = (name: string): Point[] =>
        Array.from(board.querySelectorAll(`[data-plug='${name}']`), (el) => {
          const r = el.getBoundingClientRect();
          return [(r.left + r.width / 2 - box.left) * scale, (r.top + r.height / 2 - box.top) * scale];
        });
      const from = ends('check');
      const to = ends('gap');
      width = canvas.width = Math.round(canvas.clientWidth * scale);
      height = canvas.height = Math.round(canvas.clientHeight * scale);
      const gradient = g.createLinearGradient(0, 0, width, 0);
      gradient.addColorStop(0, light ? '#1749b0' : '#3b78f0');
      gradient.addColorStop(1, light ? '#4a88f7' : '#9cc6ff');
      glow = gradient;
      const before = cables;
      cables = latest.current.links.flatMap((link) => {
        const start = from[link.from];
        const end = to[link.to];
        if (!start || !end) return [];
        const [x0, y0] = start;
        const [x1, y1] = end;
        const bend = (x1 - x0) * 0.52;
        const points = Array.from({ length: PIECES + 1 }, (_, s): Point => {
          const u = s / PIECES;
          const v = 1 - u;
          const [a, b, c, d] = [v ** 3, 3 * v * v * u, 3 * v * u * u, u ** 3];
          return [a * x0 + b * (x0 + bend) + c * (x1 - bend) + d * x1, (a + b) * y0 + (c + d) * y1];
        });
        const old = before.find((c) => same(c.link, link));
        return [{ points, link, head: old?.head ?? 0, tail: old?.tail ?? 0 }];
      });
      wake.current();
    };

    const between = (points: Point[], at: number): Point => {
      const i = Math.min(PIECES - 1, Math.floor(at));
      const a = points[i] ?? [0, 0];
      const b = points[i + 1] ?? a;
      return [a[0] + (b[0] - a[0]) * (at - i), a[1] + (b[1] - a[1]) * (at - i)];
    };
    const trace = (points: Point[], from: number, to: number) => {
      const a = from * PIECES;
      const b = to * PIECES;
      g.beginPath();
      g.moveTo(...between(points, a));
      points.forEach((p, i) => i > a && i < b && g.lineTo(...p));
      g.lineTo(...between(points, b));
    };
    const stroke = (alpha: number, line: number) => {
      g.globalAlpha = alpha;
      g.lineWidth = line * scale;
      g.stroke();
    };

    const draw = (now: number) => {
      frame = 0;
      const dt = Math.min(0.05, last ? (now - last) / 1000 : 0.016);
      const calm = still.matches;
      last = now;
      clock += dt;
      g.globalCompositeOperation = 'source-over';
      g.clearRect(0, 0, width, height);
      g.lineCap = 'round';
      g.lineJoin = 'round';
      g.strokeStyle = light ? '#36455f' : '#a3b1c7';
      for (const c of cables) {
        trace(c.points, 0, 1);
        stroke(latest.current.hot === c.link.from ? 0.55 : 0.16, 1);
      }

      g.globalCompositeOperation = light ? 'source-over' : 'lighter';
      let busy = false;
      cables.forEach((c, i) => {
        if (c.link.on) {
          if (c.tail) c.head = c.tail = 0;
          c.head = calm ? 1 : Math.min(1, c.head + dt / GROW);
        } else if (c.head) {
          c.tail = calm ? 1 : Math.min(1, c.tail + dt / LEAVE);
          if (c.tail === 1) c.head = c.tail = 0;
        }
        if (!c.head) return;
        const a = soft(c.tail);
        const b = soft(c.head);
        busy = true;
        if (b - a < 0.002) return;
        g.strokeStyle = glow;
        trace(c.points, a, b);
        stroke(0.07, 13);
        stroke(0.16, 5.5);
        stroke(0.95, 1.7);
        if (calm) return;
        // A light runs along; while the cable is still growing it is its end.
        const at = c.head < 1 ? b : (clock * 0.34 + i * 0.382) % 1.35;
        const length = 0.16;
        g.strokeStyle = light ? '#0c2f7d' : '#eaf3ff';
        for (let s = 0; s < 7; s++) {
          const e = at - (s / 7) * length;
          const f = e - length / 7;
          if (e <= a || f >= b) continue;
          trace(c.points, Math.max(a, f), Math.min(b, e));
          stroke(0.85 * (1 - s / 7) ** 1.6, 2.6 - s * 0.16);
        }
      });
      if (busy && seen && !calm) frame = requestAnimationFrame(draw);
      else last = 0;
    };

    wake.current = () => {
      if (!frame && width && (seen || still.matches)) frame = requestAnimationFrame(draw);
    };
    lay.current = measure;
    const wakeNow = () => wake.current();
    const resized = new ResizeObserver(measure);
    resized.observe(board);
    const visible = new IntersectionObserver(
      ([e]) => {
        seen = Boolean(e?.isIntersecting);
        wake.current();
      },
      { rootMargin: '60px' },
    );
    visible.observe(canvas);
    still.addEventListener('change', wakeNow);
    return () => {
      resized.disconnect();
      visible.disconnect();
      cancelAnimationFrame(frame);
      still.removeEventListener('change', wakeNow);
      wake.current = lay.current = () => undefined;
    };
  }, [light]);

  // Other rows or other cables have other ends.
  useEffect(() => lay.current(), [links]);
  useEffect(() => wake.current(), [hot]);

  return <canvas ref={ref} className="gapplan__cables" aria-hidden="true" />;
}
