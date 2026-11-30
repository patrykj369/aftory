// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Scroll-scrubbed image sequences (prerendered in Blender, web/site/render).
//
// The section's scroll position picks a frame: the same position always shows
// the same frame, so scrolling back, jumping, resizing or reloading half-way
// lands on the right picture without replaying anything. Frames load only when
// the section comes near the viewport, coarse to fine (every 8th, 4th, 2nd,
// then the rest), and the nearest loaded frame is drawn until the exact one
// arrives. The canvas is sized to the cropped part of the frame in frame
// pixels, so drawing is a plain copy. On compact screens and with reduced
// motion nothing is loaded: the section shows its key frame as an <img>.
import { useEffect, type RefObject } from 'react';
import { MQ } from '../motion/mq';
import { cover, type Crop } from './fit';

export interface ScrubOpts {
  section: RefObject<HTMLElement | null>;
  stage: RefObject<HTMLElement | null>;
  canvas: RefObject<HTMLCanvasElement | null>;
  /** URL of frame i */
  url: (i: number) => string;
  n: number;
  fw: number;
  fh: number;
  /** key frame shown statically (compact screens, reduced motion) */
  still: number;
  fx?: number;
  fy?: number;
  /** called whenever the shown frame changes; `at` maps normalised frame coordinates to stage pixels */
  onFrame?: (i: number, at: (p: readonly number[]) => [number, number], p: number) => void;
}

export function useScrub(o: ScrubOpts) {
  useEffect(() => {
    const sec = o.section.current, stage = o.stage.current, cv = o.canvas.current;
    if (!sec || !stage || !cv) return;
    let crop: Crop = { x: 0, y: 0, w: o.fw, h: o.fh };
    let bw = 1, bh = 1;
    const at = (p: readonly number[]): [number, number] => [((p[0]! * o.fw - crop.x) / crop.w) * bw, ((p[1]! * o.fh - crop.y) / crop.h) * bh];
    const measure = () => {
      const r = stage.getBoundingClientRect();
      bw = r.width || 1; bh = r.height || 1;
      crop = cover(o.fw, o.fh, bw, bh, o.fx ?? 0.5, o.fy ?? 0.5);
    };
    const mq = window.matchMedia(MQ.full);
    let shown = -1;
    const imgs: (HTMLImageElement | null)[] = new Array(o.n).fill(null);
    const ctx = cv.getContext('2d', { alpha: false });
    let raf = 0, loading = false, live = false;

    const draw = (i: number, force = false) => {
      let j = -1;
      for (let d = 0; d < o.n; d++) {
        if (imgs[i - d]) { j = i - d; break; }
        if (imgs[i + d]) { j = i + d; break; }
      }
      if (j < 0 || !ctx) return;
      const w = Math.round(crop.w), h = Math.round(crop.h);
      if (cv.width !== w || cv.height !== h) { cv.width = w; cv.height = h; force = true; }
      if (j === shown && !force) return;
      ctx.drawImage(imgs[j]!, crop.x, crop.y, crop.w, crop.h, 0, 0, w, h);
      shown = j;
    };
    const progress = () => {
      const r = sec.getBoundingClientRect();
      const span = r.height - window.innerHeight;
      return span > 0 ? Math.min(1, Math.max(0, -r.top / span)) : 0;
    };
    let want = -1;
    const update = (force = false) => {
      raf = 0;
      const p = progress();
      const i = Math.round(p * (o.n - 1));
      draw(i, force);
      if (i !== want || force) { want = i; o.onFrame?.(i, at, p); }
    };
    const onScroll = () => { if (!raf) raf = requestAnimationFrame(() => update()); };
    const order = () => {
      const seen = new Set<number>(), out: number[] = [];
      const add = (i: number) => { if (i >= 0 && i < o.n && !seen.has(i)) { seen.add(i); out.push(i); } };
      add(Math.round(progress() * (o.n - 1)));
      add(0); add(o.n - 1);
      for (const step of [8, 4, 2, 1]) for (let i = 0; i < o.n; i += step) add(i);
      return out;
    };
    const load = () => {
      if (loading) return;
      loading = true;
      const queue = order();
      let active = 0;
      const next = () => {
        while (active < 4 && queue.length) {
          const i = queue.shift()!;
          const im = new Image();
          im.decoding = 'async';
          active++;
          im.onload = () => {
            im.decode().catch(() => undefined).finally(() => {
              imgs[i] = im; active--;
              if (Math.abs(i - want) <= 1 || shown < 0) update(true);
              next();
            });
          };
          im.onerror = () => { active--; next(); };
          im.src = o.url(i);
        }
      };
      next();
    };
    const io = new IntersectionObserver((es) => {
      for (const e of es) if (e.isIntersecting && live) load();
    }, { rootMargin: '120% 0px' });
    const ro = new ResizeObserver(() => { measure(); if (live) update(true); else o.onFrame?.(o.still, at, 1); });

    const apply = () => {
      live = mq.matches;
      sec.classList.toggle('is-scrub', live);
      measure();
      if (live) { window.addEventListener('scroll', onScroll, { passive: true }); io.observe(sec); update(true); }
      else { window.removeEventListener('scroll', onScroll); o.onFrame?.(o.still, at, 1); }
    };
    apply();
    ro.observe(stage);
    mq.addEventListener('change', apply);
    return () => {
      mq.removeEventListener('change', apply);
      window.removeEventListener('scroll', onScroll);
      io.disconnect(); ro.disconnect();
      if (raf) cancelAnimationFrame(raf);
      for (const im of imgs) if (im) im.src = '';
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
}
