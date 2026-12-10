// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Scroll-scrubbed image sequences (prerendered in Blender, web/site/render).
//
// The section's scroll position picks a frame: the same position always shows
// the same frame, so scrolling back, jumping, resizing or reloading half-way
// lands on the right picture without replaying anything.
//
// Three frame numbers are kept apart:
//   requested  the frame the scroll position asks for,
//   loaded     frames whose compressed bytes are in memory (all of them, once
//              the scene came near: a WebP frame is 10-150 kB),
//   displayed  the frame actually drawn on the canvas.
// Only a window of frames around the requested one is decoded (ImageBitmap,
// decoded off the main thread), within a byte budget; the rest are closed.
// While the requested frame is not decoded yet, the nearest decoded one is
// drawn, and everything laid over the picture (labels, live screens, Afi's
// face, occlusion masks) is placed from the anchors of the DISPLAYED frame,
// in the same callback that drew it. Overlays never run ahead of the image.
//
// A scene may come in several tracks (aspect ratios: 16:9, 21:9, 32:9, each
// with its own anchors, all with the same vertical framing) and each track in
// several widths. The track closest to the stage's aspect and the smallest
// width that needs no upscaling at the device pixel ratio are chosen; a
// change (resize, monitor move) switches only once the new track's anchors and
// first frame are ready. The poster <img> stays visible until the canvas has a
// valid frame. Scenes far from the viewport release their frames (director).
import { useEffect, type RefObject } from 'react';
import { MQ } from '../motion/mq';
import { cover, type Crop } from './fit';
import { register } from './director';

export type Anchors = Record<string, unknown>;
export interface Variant { /** frames at `${dir}/fNNN.webp` (URL prefix) */ dir: string; w: number; h: number }
export interface Track {
  /** frame aspect ratio (w / h) */
  aspect: number;
  /** per-frame anchors for this framing (normalised coordinates, shared by all widths) */
  anchors: Anchors[] | (() => Promise<Anchors[]>);
  variants: Variant[];
}
export interface FrameInfo {
  /** displayed frame index */
  i: number;
  /** progress that matches the displayed frame (0..1) */
  p: number;
  /** progress the scroll position asks for (0..1) */
  want: number;
  /** anchors of the displayed frame */
  f: Anchors;
  /** maps normalised frame coordinates to stage pixels for the displayed frame's crop */
  at: (q: readonly number[]) => [number, number];
  /** stage size in CSS px */
  sw: number; sh: number;
  /** true when the stage was resized or the track changed since the last call */
  moved: boolean;
}

/** a crop parameter: fixed, or from the stage and frame size (and the progress the scroll asks for) */
export type Fit = number | ((sw: number, sh: number, fw: number, fh: number, p: number) => number);

export interface ScrubOpts {
  section: RefObject<HTMLElement | null>;
  stage: RefObject<HTMLElement | null>;
  canvas: RefObject<HTMLCanvasElement | null>;
  n: number;
  tracks: Track[];
  /** key frame shown statically (compact screens, reduced motion) */
  still: number;
  /** object-position of the crop (0..1); a function may move it with the stage size */
  fx?: Fit;
  fy?: Fit;
  /** zoom out of the cover fit (>= 1) where the set would not fit beside the copy */
  fz?: Fit;
  name?: string;
  /** called after every draw with the displayed frame, and for the still when static */
  onFrame?: (o: FrameInfo) => void;
}

// numbers (also inside arrays and objects) between two frames' anchors
const mix = (a: unknown, b: unknown, t: number): unknown => {
  if (typeof a === 'number' && typeof b === 'number') return a + (b - a) * t;
  if (Array.isArray(a) && Array.isArray(b) && a.length === b.length) return a.map((v, k) => mix(v, b[k], t));
  if (a && b && typeof a === 'object' && typeof b === 'object' && !Array.isArray(a)) {
    const o: Record<string, unknown> = {};
    for (const k of Object.keys(a)) o[k] = k in (b as object) ? mix((a as Anchors)[k], (b as Anchors)[k], t) : (a as Anchors)[k];
    return o;
  }
  return a;
};

const BUDGET = 96 * 1024 * 1024; // decoded bytes per scene
const AHEAD = 14;                 // decoded frames ahead in the scroll direction
const BEHIND = 4;                 // and behind it

interface Live {
  track: Track; v: Variant; anchors: Anchors[];
  blobs: (Blob | null)[]; bmps: (ImageBitmap | null)[];
  fetching: Set<number>; decoding: Set<number>; ctl: AbortController; cap: number;
}

export function useScrub(o: ScrubOpts) {
  useEffect(() => {
    const sec = o.section.current, stage = o.stage.current, cv = o.canvas.current;
    if (!sec || !stage || !cv) return;
    const mq = window.matchMedia(MQ.full);
    const ctx = cv.getContext('2d', { alpha: false });
    let dead = false, live = false, near = false;
    let sw = 1, sh = 1, moved = true;
    let cur: Live | null = null;      // track being displayed
    let next: Live | null = null;     // track being prepared after a resize
    let shown = -1, shownT = 0, want = 0, wantF = 0, wantP = 0, ready = false, dir = 1;
    let crop: Crop = { x: 0, y: 0, w: 1, h: 1 };

    const val = (v: Fit | undefined, fw: number, fh: number, d = 0.5, p = wantP) => (typeof v === 'function' ? v(sw, sh, fw, fh, p) : v ?? d);
    const measure = () => {
      const r = stage.getBoundingClientRect();
      sw = r.width || 1; sh = r.height || 1;
    };
    const pick = (): [Track, Variant] => {
      const a = sw / sh;
      const track = o.tracks.reduce((b, t) => (Math.abs(Math.log(t.aspect / a)) < Math.abs(Math.log(b.aspect / a)) ? t : b));
      const dpr = Math.min(window.devicePixelRatio || 1, 2);
      const vs = [...track.variants].sort((x, y) => x.w - y.w);
      // enough frame pixels for the crop as it is shown (a pulled-back band needs fewer than a cover fit)
      const ok = vs.find((v) => (sw * dpr) / cover(v.w, v.h, sw, sh, 0.5, 0.5, val(o.fz, v.w, v.h, 1, 0.5)).w <= 1.02);
      return [track, ok ?? vs[vs.length - 1]!];
    };
    const cropFor = (v: Variant) => cover(v.w, v.h, sw, sh, val(o.fx, v.w, v.h), val(o.fy, v.w, v.h), val(o.fz, v.w, v.h, 1));
    const at = (q: readonly number[]): [number, number] => {
      const v = cur?.v;
      if (!v) return [q[0]! * sw, q[1]! * sh];
      return [((q[0]! * v.w - crop.x) / crop.w) * sw, ((q[1]! * v.h - crop.y) / crop.h) * sh];
    };
    const url = (v: Variant, i: number) => `${v.dir}/f${String(i).padStart(3, '0')}.webp`;
    const requested = (p: number) => Math.round(p * (o.n - 1));

    const make = async (track: Track, v: Variant): Promise<Live | null> => {
      const anchors = typeof track.anchors === 'function' ? await track.anchors() : track.anchors;
      if (dead) return null;
      const cap = Math.max(6, Math.floor(BUDGET / (v.w * v.h * 4)));
      return { track, v, anchors, blobs: new Array(o.n).fill(null), bmps: new Array(o.n).fill(null), fetching: new Set(), decoding: new Set(), ctl: new AbortController(), cap };
    };
    const drop = (L: Live | null) => {
      if (!L) return;
      L.ctl.abort();
      L.bmps.forEach((b) => b?.close());
      L.bmps.fill(null);
    };

    // ---- loading: compressed bytes for all frames, nearest first, coarse to fine
    const order = (L: Live) => {
      const seen = new Set<number>(), out: number[] = [];
      const add = (i: number) => { if (i >= 0 && i < o.n && !seen.has(i) && !L.blobs[i]) { seen.add(i); out.push(i); } };
      for (let d = 0; d <= AHEAD; d++) { add(want + d * dir); if (d <= BEHIND) add(want - d * dir); }
      add(0); add(o.n - 1);
      for (const step of [8, 4, 2, 1]) for (let i = 0; i < o.n; i += step) add(i);
      return out;
    };
    const fetchAll = (L: Live) => {
      const q = order(L);
      const pump = () => {
        while (L.fetching.size < 4 && q.length && !L.ctl.signal.aborted) {
          // re-prioritise: frames near the requested one jump the queue
          q.sort((a, b) => Math.abs(a - want) - Math.abs(b - want) - (a % 8 === 0 ? 0.5 : 0) + (b % 8 === 0 ? 0.5 : 0));
          const i = q.shift()!;
          if (L.blobs[i]) continue;
          L.fetching.add(i);
          fetch(url(L.v, i), { signal: L.ctl.signal })
            .then((r) => (r.ok ? r.blob() : null))
            .then((b) => { L.blobs[i] = b; L.fetching.delete(i); if (b) decodeNear(L); pump(); })
            .catch(() => { L.fetching.delete(i); if (!L.ctl.signal.aborted) pump(); });
        }
      };
      pump();
    };
    // ---- decoding: a bounded window around the requested frame
    const decodeNear = (L: Live) => {
      if (L.ctl.signal.aborted || !near) return;
      const target: number[] = [];
      // more frames ahead in the direction of scrolling than behind it
      for (let d = 0; d <= AHEAD && target.length < L.cap; d++) {
        for (const i of d ? (d <= BEHIND ? [want + d * dir, want - d * dir] : [want + d * dir]) : [want]) if (i >= 0 && i < o.n) target.push(i);
      }
      // keep the window, the displayed frame and, in what is left of the budget,
      // the nearest one-in-eight frames as fallbacks for a fast jump; close the rest
      const keep = new Set(target);
      if (shown >= 0) keep.add(shown);
      const spare = L.bmps.map((b, i) => (b && !keep.has(i) && i % 8 === 0 ? i : -1)).filter((i) => i >= 0)
        .sort((a, b) => Math.abs(a - want) - Math.abs(b - want)).slice(0, Math.max(0, L.cap - keep.size));
      for (const i of spare) keep.add(i);
      L.bmps.forEach((b, i) => { if (b && !keep.has(i)) { b.close(); L.bmps[i] = null; } });
      for (const i of target) {
        const b = L.blobs[i];
        if (!b || L.bmps[i] || L.decoding.has(i)) continue;
        if (L.decoding.size >= 3) break;
        L.decoding.add(i);
        createImageBitmap(b).then((bm) => {
          L.decoding.delete(i);
          if (L.ctl.signal.aborted || dead) { bm.close(); return; }
          L.bmps[i] = bm;
          if (L === next) promote();
          else if (L === cur && (Math.abs(i - want) < Math.abs(shown - want) || shown < 0)) paint(true);
          decodeNear(L);
        }).catch(() => { L.decoding.delete(i); });
      }
    };

    // ---- drawing + overlays, atomically
    const nearest = (L: Live, i: number) => {
      for (let d = 0; d < o.n; d++) {
        if (L.bmps[i - d]) return i - d;
        if (L.bmps[i + d]) return i + d;
      }
      return -1;
    };
    const paint = (force = false) => {
      const L = cur;
      if (!L || !ctx) return;
      // between two decoded frames the next one is blended in by the fraction of
      // the way to it, so a slow or eased scroll glides instead of stepping 1 frame
      // per ~27 px; otherwise the nearest decoded frame is drawn
      const b = Math.floor(wantF), t0 = wantF - b;
      const blend = t0 > 0.02 && t0 < 0.98 && b + 1 < o.n && !!L.bmps[b] && !!L.bmps[b + 1];
      const j = blend ? b : nearest(L, want);
      if (j < 0) return;
      const t = blend ? Math.round(t0 * 32) / 32 : 0;
      const c = cropFor(L.v);
      const w = Math.round(c.w), h = Math.round(c.h);
      const resized = cv.width !== w || cv.height !== h || c.x !== crop.x || c.y !== crop.y;
      if (j === shown && t === shownT && !force && !resized && !moved) return;
      crop = c;
      if (cv.width !== w || cv.height !== h) { cv.width = w; cv.height = h; }
      if (c.y < 0 || c.x < 0) {
        // zoomed out: draw the part of the crop that lies on the frame, the rest stays empty
        const k = w / c.w, x0 = Math.max(0, c.x), y0 = Math.max(0, c.y), x1 = Math.min(L.v.w, c.x + c.w), y1 = Math.min(L.v.h, c.y + c.h);
        ctx.clearRect(0, 0, w, h);
        const dy0 = (y0 - c.y) * k, dy1 = (y1 - c.y) * k, fade = (dy1 - dy0) * 0.12;
        ctx.drawImage(L.bmps[j]!, x0, y0, x1 - x0, y1 - y0, (x0 - c.x) * k, dy0, (x1 - x0) * k, dy1 - dy0);
        if (t) {
          ctx.globalAlpha = t;
          ctx.drawImage(L.bmps[j + 1]!, x0, y0, x1 - x0, y1 - y0, (x0 - c.x) * k, dy0, (x1 - x0) * k, dy1 - dy0);
          ctx.globalAlpha = 1;
        }
        // soften the picture's own top and bottom edges into the empty bands
        ctx.globalCompositeOperation = 'destination-out';
        for (const [a, b] of [[dy0, dy0 + fade], [dy1, dy1 - fade]] as const) {
          const g = ctx.createLinearGradient(0, a, 0, b);
          g.addColorStop(0, 'rgba(0,0,0,1)'); g.addColorStop(1, 'rgba(0,0,0,0)');
          ctx.fillStyle = g; ctx.fillRect(0, Math.min(a, b), w, fade);
        }
        // and the resampled edge rows themselves (a faint line otherwise)
        ctx.fillStyle = '#000'; ctx.fillRect(0, dy0 - 2, w, 3); ctx.fillRect(0, dy1 - 1, w, 3);
        ctx.globalCompositeOperation = 'source-over';
      } else {
        ctx.drawImage(L.bmps[j]!, c.x, c.y, c.w, c.h, 0, 0, w, h);
        if (t) {
          ctx.globalAlpha = t;
          ctx.drawImage(L.bmps[j + 1]!, c.x, c.y, c.w, c.h, 0, 0, w, h);
          ctx.globalAlpha = 1;
        }
      }
      shown = j; shownT = t;
      if (!ready) { ready = true; sec.classList.add('is-ready'); }
      const a = L.anchors[j], a1 = t ? L.anchors[j + 1] : undefined;
      const f = a && a1 ? (mix(a, a1, t) as Anchors) : a;
      if (f) o.onFrame?.({ i: j, p: o.n > 1 ? (j + t) / (o.n - 1) : 0, want: wantP, f, at, sw, sh, moved });
      moved = false;
    };
    const promote = () => {
      const N = next;
      if (!N || nearest(N, want) < 0) return;
      const old = cur;
      cur = N; next = null; moved = true;
      drop(old);
      paint(true);
    };
    let pending: Variant | null = null;
    const prepare = async () => {
      const [t, v] = pick();
      if (cur?.v === v || next?.v === v || pending === v) return;
      drop(next); next = null;
      pending = v;
      const L = await make(t, v);
      if (pending === v) pending = null;
      if (!L || dead || pick()[1] !== v) return;
      if (!cur) { cur = L; moved = true; } else next = L;
      if (near) { fetchAll(L); decodeNear(L); }
    };

    // ---- static: the key frame as the poster with overlays
    const still = async () => {
      const [t] = pick();
      const anchors = typeof t.anchors === 'function' ? await t.anchors() : t.anchors;
      if (dead || live) return;
      const v = t.variants[0]!;
      crop = cover(v.w, v.h, sw, sh, val(o.fx, v.w, v.h), val(o.fy, v.w, v.h), val(o.fz, v.w, v.h, 1));
      // the poster image shows exactly this crop, so the labels land on it
      const img = stage.querySelector<HTMLImageElement>('.scene__still');
      if (img) {
        const kx = sw / crop.w, ky = sh / crop.h;
        Object.assign(img.style, { objectFit: 'fill', inset: 'auto', maxWidth: 'none', maxHeight: 'none', left: `${(-crop.x * kx).toFixed(1)}px`, top: `${(-crop.y * ky).toFixed(1)}px`, width: `${(v.w * kx).toFixed(1)}px`, height: `${(v.h * ky).toFixed(1)}px` });
      }
      const f = anchors[o.still];
      const atS = (q: readonly number[]): [number, number] => [((q[0]! * v.w - crop.x) / crop.w) * sw, ((q[1]! * v.h - crop.y) / crop.h) * sh];
      if (f) o.onFrame?.({ i: o.still, p: 1, want: 1, f, at: atS, sw, sh, moved: true });
    };

    const frame = (p: number, force: boolean) => {
      if (!live) return;
      wantP = p;
      wantF = Math.max(0, Math.min(o.n - 1, p * (o.n - 1)));
      const i = requested(p);
      const changed = i !== want;
      if (i !== want) dir = i > want ? 1 : -1;
      want = i;
      if (force) { measure(); moved = true; void prepare(); }
      if (cur && (changed || force)) decodeNear(cur);
      if (next && changed) decodeNear(next);
      paint(force);
    };
    const setNear = (on: boolean) => {
      near = on;
      if (!live) return;
      if (on) { void prepare().then(() => { if (cur && near) { fetchAll(cur); decodeNear(cur); } }); }
      else { drop(cur); drop(next); next = null; if (cur) cur = { ...cur, bmps: new Array(o.n).fill(null), fetching: new Set(), decoding: new Set(), ctl: new AbortController() }; shown = -1; }
    };

    // canvas memory can be reclaimed by the browser (context loss): repaint when it is back
    const onRestore = () => { shown = -1; paint(true); };
    cv.addEventListener('contextrestored', onRestore);

    let off: (() => void) | null = null;
    const apply = () => {
      live = mq.matches;
      sec.classList.toggle('is-scrub', live);
      measure();
      if (live) {
        if (!off) off = register({ el: sec, name: o.name, frame, near: setNear });
      } else {
        off?.(); off = null;
        drop(cur); drop(next); cur = next = null; shown = -1; ready = false;
        sec.classList.remove('is-ready');
        void still();
      }
    };
    const ro = new ResizeObserver(() => { measure(); moved = true; if (!live) void still(); });
    apply();
    ro.observe(stage);
    mq.addEventListener('change', apply);
    return () => {
      dead = true;
      mq.removeEventListener('change', apply);
      cv.removeEventListener('contextrestored', onRestore);
      off?.(); ro.disconnect();
      drop(cur); drop(next);
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
}

/** One 16:9-or-other track from a single folder of frames (the layout used before tracks). */
export const single = (dir: string, w: number, h: number, anchors: Track['anchors'], more: Variant[] = []): Track => ({ aspect: w / h, anchors, variants: [{ dir, w, h }, ...more] });
