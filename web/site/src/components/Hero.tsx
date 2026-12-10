// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Hero and the story "forty days": one set, one camera, rendered in Blender
// (web/site/render/hero.py, story.py, infra.py).
//
// Hero: a 3 s intro played once (video): a light sweep reveals the customer's
// server racks (Afi on the first), the camera pushes in,
// the release's light path runs in along the row, Afi wakes and the
// servers light where evidence arrived. The poster (first frame) is the LCP
// image, so the composition and the title are there at once.
//
// Story: scrolling continues from the last intro frame: the copy is masked
// away, the camera pulls back to the three installations (racks in a data
// centre for the cloud, the customer's server room,
// workstation) and the Aftory console standing in the set. Its screen shows
// Aftory's installed-base view as live HTML (laid on the rendered screen with
// a homography), with every state taken from src/demo/story.ts. The scroll
// position picks the frame, so it is deterministic in both directions.
//
// Afi's face is drawn live on the rendered body from per-frame anchors, so
// the eyes follow what happens; faces react to events and time, never to an
// installation's state. Compact screens and reduced motion get the hero only
// (final frame for reduced motion) and the story as the Days list.
import { useEffect, useRef } from 'react';
import type { Copy } from '../i18n';
import AfiFace, { type AfiFaceApi, type FaceName } from '../cinema/AfiFace';
import { cover } from '../cinema/fit';
import { useScrub } from '../cinema/useScrub';
import { tracksFor } from '../cinema/tracks';
import { onPointer } from '../cinema/director';
import heroAnchors from '../cinema/hero-anchors.json';
import heroTracks from '../cinema/hero-tracks.json';
import { beats } from '../demo/story';
import { StatusIcon } from './Status';
import ConsoleView, { CON_W, CON_H, setConsole } from './ConsoleView';
import { quadMatrix, type Pt } from '../cinema/quad';

const FW = 1600, FH = 900;
// The hero comes in framing tracks (16:9, 21:9, 32:9), each a few widths, all
// rendered with the same vertical field of view: a wide track shows the 16:9
// frame in its centre plus more of the set at the sides. The track nearest the
// window's aspect is used; its anchors are the 16:9 ones moved in (x' = 0.5 +
// (x - 0.5) * 16:9 / aspect). Widths are downscales only.
type HTrack = { aspect: number; dir: string; widths: number[] };
const HT = [...(heroTracks as HTrack[])].sort((a, b) => a.aspect - b.aspect);
const BASE_A = FW / FH;
const hTrack = (a: number) => HT.reduce((b, t) => (Math.abs(Math.log(t.aspect / a)) < Math.abs(Math.log(b.aspect / a)) ? t : b));
const hWidth = (t: HTrack, px: number) => { const ws = [...t.widths].sort((x, y) => x - y); return ws.find((w) => w >= px * 0.98) ?? ws[ws.length - 1]!; };
const hSet = (t: HTrack, kind: 'poster' | 'end', ext: string) => t.widths.map((w) => `${BASE}hero/${t.dir}/${kind}-${w}.${ext} ${w}w`).join(', ');
// media query bounds between neighbouring tracks (geometric mean of their aspects)
const hMedia = (i: number) => {
  const lo = i > 0 ? Math.sqrt(HT[i - 1]!.aspect * HT[i]!.aspect) : 0, hi = i < HT.length - 1 ? Math.sqrt(HT[i]!.aspect * HT[i + 1]!.aspect) : 0;
  return [lo ? `(min-aspect-ratio: ${Math.round(lo * 1000)}/1000)` : '', hi ? `(max-aspect-ratio: ${Math.round(hi * 1000) - 1}/1000)` : ''].filter(Boolean).join(' and ') || undefined;
};
const B0 = HT.find((t) => Math.abs(t.aspect - BASE_A) < 0.02) ?? HT[0]!;
const BASE = `${import.meta.env.BASE_URL}cinema/`;
type HFrame = { face: number[][]; cell: number[] };
const HF = (heroAnchors as { fps: number; frames: HFrame[] }).frames;
const FPS = (heroAnchors as { fps: number }).fps;
const LAST = HF.length - 1;
type SFrame = Record<string, number[] | number[][]> & { P?: { q: number[][] }; PO?: number[][][] };

// a mask that is opaque except where the given polygons (stage px) lie
const occMask = (w: number, h: number, polys: [number, number][][]) => {
  const d = polys.map((poly) => `M${poly.map(([x, y]) => `${x.toFixed(1)} ${y.toFixed(1)}`).join('L')}Z`).join('');
  const svg = `<svg xmlns='http://www.w3.org/2000/svg' width='${w.toFixed(0)}' height='${h.toFixed(0)}'><defs><mask id='m'><rect width='100%' height='100%' fill='white'/><path d='${d}' fill='black'/></mask></defs><rect width='100%' height='100%' fill='white' mask='url(%23m)'/></svg>`;
  return `url("data:image/svg+xml,${svg.replace(/</g, '%3C').replace(/>/g, '%3E')}")`;
};
// story anchors are fetched with the frames, not in the first bundle
type SDT = { n: number; w: number; h: number; frames: SFrame[] };
const SD_META = { n: 180, w: 1440, h: 810 };
const KEYS = ['cloud', 'server', 'ws'] as const;

// One crop for the hero (poster, intro video) and the story canvas, so the cut
// from the intro to the story is seamless. Afi sits near the top of the frame:
// on screens wider than 16:9 the crop is moved up so the top of Afi's body
// always stays below the navigation bar (never under it).
const NAV = 76;
const AFI_TOP = (() => { const [c, , u] = HF[LAST]!.face; return c![1]! + (u![1]! - c![1]!) * 5.4; })();
// Phones (portrait): the set is a wide band (about two thirds of the frame's width), so the
// whole row with Afi reads as on a large screen. In the hero the band sits under the copy;
// once the story starts it glides up and the caption takes the lower part of the screen.
const PHONE = (sw: number, sh: number) => sw < 900 && sh > sw * 1.1;
const ease = (p: number, a: number, b: number) => { const k = Math.min(1, Math.max(0, (p - a) / (b - a))); return k * k * (3 - 2 * k); };
const PULL = [0.025, 0.17] as const;
// screen y (px) where the hero band starts on phones: just under the copy, measured in layout
let heroBandTop = -1;
const heroFz = (sw: number, sh: number, fw: number, fh: number, _p = 0) => {
  if (!PHONE(sw, sh)) return 1;
  return Math.max(1, Math.max(sw / fw, sh / fh) / (sw / (0.66 * fw)));
};
const heroFx = (sw: number, sh: number, _fw = FW, _fh = FH, _p = 0) => (PHONE(sw, sh) ? 0.5 : sw / sh < 1.25 ? 0.64 : 0.5);
// The story's console (Aftory's view on the big screen) must be whole on every
// screen shape: where the cover crop would cut it (screens narrower than the
// frame, e.g. 16:10, 4:3), the crop slides sideways to keep it in. The slide is
// worked out per frame from the console's corners, smoothed over neighbouring
// frames so it reads as part of the camera move, and starts from the hero's crop.
let conX: [number, number][] | null = null; // console x extent per frame, base track
const STORY_BASE = SD_META.w / SD_META.h;
const planCache = new Map<string, { z: number[]; fx: number[] }>();
const ZMAX = 1.4; // at most this much zoomed out (dark bands above and below) on near-square screens
const smooth = (v: number[], R: number) => v.map((_, i) => {
  let t = 0, n = 0;
  for (let d = -R; d <= R; d++) { const x = v[i + d]; if (x !== undefined) { t += x; n++; } }
  return t / n;
});
const conPlan = (A: number, cw: number, dflt: number, zmax: number) => {
  const key = `${A.toFixed(3)}:${cw.toFixed(3)}:${dflt}:${zmax}`;
  const hit = planCache.get(key);
  if (hit) return hit;
  const m = 0.02, k = STORY_BASE / A;
  const ext = conX!.map(([a, b]) => [0.5 + (a - 0.5) * k, 0.5 + (b - 0.5) * k] as const);
  // zoom out only where the console is wider than the crop (widest need nearby, then eased)
  const need = ext.map(([x0, x1]) => Math.min(zmax, Math.max(1, (x1 - x0 + 2 * m) / cw)));
  const z = smooth(need.map((_, i) => Math.max(...need.slice(Math.max(0, i - 4), i + 5))), 4);
  // the range of crop positions that keeps the console whole, per frame
  const range = ext.map(([x0, x1], i) => {
    const w = Math.min(1, cw * z[i]!);
    if (w >= 0.999) return [0.5, 0.5] as const;
    const lo = Math.max(0, (x1 + m - w) / (1 - w)), hi = Math.min(1, (x0 - m) / (1 - w));
    return lo <= hi ? ([lo, hi] as const) : ([(lo + hi) / 2, (lo + hi) / 2] as const);
  });
  const fit = (v: number[]) => v.map((f, i) => Math.min(range[i]![1], Math.max(range[i]![0], f)));
  // as close to the usual crop as allowed, smoothed, and back inside the range
  let fx = fit(range.map(() => dflt));
  for (let r = 0; r < 4; r++) fx = fit(smooth(fx, 4));
  const plan = { z, fx };
  planCache.set(key, plan);
  return plan;
};
const along = (v: number[], p: number) => {
  const at = Math.min(v.length - 1, Math.max(0, p * (v.length - 1))), i = Math.floor(at);
  return v[i]! + ((v[i + 1] ?? v[i]!) - v[i]!) * (at - i);
};
const planFor = (sw: number, sh: number, fw: number, fh: number, p: number) => {
  if (!conX || p <= 0) return null;
  // the crop's width (share of the frame) before any slide: phones show their band
  const z0 = heroFz(sw, sh, fw, fh), s = Math.max(Math.max(sw / fw, sh / fh) / z0, sw / fw);
  const cw = sw / s / fw;
  if (cw >= 0.999) return null;
  return conPlan(fw / fh, cw, heroFx(sw, sh), PHONE(sw, sh) ? 1 : ZMAX);
};
const storyFx = (sw: number, sh: number, fw = FW, fh = FH, p = 0) => {
  const dflt = heroFx(sw, sh), pl = planFor(sw, sh, fw, fh, p);
  return pl ? dflt + (along(pl.fx, p) - dflt) * ease(p, 0, 0.04) : dflt;
};
const storyFz = (sw: number, sh: number, fw = FW, fh = FH, p = 0) => {
  const pl = planFor(sw, sh, fw, fh, p);
  const z0 = heroFz(sw, sh, fw, fh, p);
  return pl ? z0 * (1 + (along(pl.z, p) - 1) * ease(p, 0, 0.04)) : z0;
};
// zoomed out on a desktop screen: the picture's band sits in the middle
const storyFy = (sw: number, sh: number, fw = FW, fh = FH, p = 0) =>
  (!PHONE(sw, sh) && storyFz(sw, sh, fw, fh, p) > 1.0005 ? 0.5 : heroFy(sw, sh, fw, fh, p));
const heroFy = (sw: number, sh: number, fw = FW, fh = FH, p = 0) => {
  const z = heroFz(sw, sh, fw, fh, p);
  const s = Math.max(Math.max(sw / fw, sh / fh) / z, sw / fw), ch = sh / s;
  if (ch > fh + 1) {
    // the band: under the hero copy, then above the story caption
    const room = (ch - fh) * s;
    const top = heroBandTop < 0 ? room : Math.max(0, Math.min(room, heroBandTop));
    return top / room + (0.3 - top / room) * ease(p, PULL[0], PULL[1]);
  }
  if (fh - ch < 1) return 0.5;
  const lim = (AFI_TOP * fh - ((NAV + 18) * ch) / sh) / (fh - ch);
  return Math.max(0, Math.min(0.5, lim));
};

// Story timeline (progress of the pinned section), matching render/story.py.
const DAYS: [number, number][] = [[0.21, 0.335], [0.335, 0.5], [0.5, 0.68], [0.68, 0.8], [0.8, 1.01]];
// when each beat's states become true in the picture (day 5: when each manifest is filed)
const SWITCH: number[][] = [[0.22, 0.22, 0.22], [0.47, 0.48, 0.49], [0.64, 0.652, 0.664], [0.79, 0.79, 0.79], [0.88, 0.88, 0.88]];
const stateAt = (p: number, i: number) => {
  let st = beats[0]!.nodes[i]!, ver = beats[0]!.versions[i]!;
  beats.forEach((b, k) => { if (p >= SWITCH[k]![i]!) { st = b.nodes[i]!; ver = b.versions[i]!; } });
  return { st, ver };
};
// Installation labels only where their installation is in view: none on the
// console close-ups (the console shows the states), one in each close-up.
const CLOSE: [number, number, string | null][] = [[0.25, 0.35, null], [0.51, 0.565, 'cloud'], [0.61, 0.69, null], [0.69, 0.8, 'server'], [0.825, 0.9, 'ws']];
const labelOn = (p: number, k: string) => {
  const c = CLOSE.find(([a, b]) => p >= a && p < b);
  return !c || c[2] === k;
};
// Afi: what to look at and which face, by time in the story (events only)
const afiAt = (p: number): [FaceName, string | null] => {
  if (p < 0.2) return ['idle', null];
  if (p < 0.34) return ['focus', 'rel'];
  if (p < 0.5) return ['idle', p < 0.42 ? 'rel' : 'server_d'];
  if (p < 0.64) return ['focus', 'cloud'];
  if (p < 0.69) return ['happy', 'cloud_c'];
  if (p < 0.735) return ['idle', 'server'];
  if (p < 0.79) return ['shock', 'server'];
  if (p < 0.8) return ['idle', 'chg_c'];
  if (p < 0.855) return ['sleep', null];
  if (p < 0.9) return ['focus', 'ws_c'];
  return ['idle', 'core'];
};

export default function Hero({ t, title }: { t: Copy; title: React.ReactNode }) {
  const sec = useRef<HTMLElement | null>(null);
  const stage = useRef<HTMLDivElement | null>(null);
  const svg = useRef<SVGSVGElement | null>(null);
  const video = useRef<HTMLVideoElement | null>(null);
  const img = useRef<HTMLImageElement | null>(null);
  const cv = useRef<HTMLCanvasElement | null>(null);
  const lab = useRef<HTMLDivElement | null>(null);
  const scr = useRef<HTMLDivElement | null>(null);
  const clipEl = useRef<HTMLDivElement | null>(null);
  const face = useRef<AfiFaceApi | null>(null);
  const story = useRef({ p: 0, intro: true });
  const d = t.days;

  // ---------- the story (pinned, scrubbed; large screens with motion only)
  useScrub({
    section: sec, stage, canvas: cv, n: SD_META.n, still: 0, name: 'story', fx: storyFx, fy: storyFy, fz: storyFz,
    tracks: tracksFor('story', SD_META.w, SD_META.h, () => import('../cinema/story.json').then((m) => {
      const frames = (m.default as unknown as SDT).frames;
      conX ??= frames.map((fr) => { const xs = (fr.P?.q ?? [[0.5, 0], [0.5, 0]]).map((c) => c[0]!); return [Math.min(...xs), Math.max(...xs)]; });
      return frames;
    })),
    onFrame: ({ i, f: fr0, at, p, want, sw, sh }) => {
      const el = sec.current, f = face.current, box = lab.current;
      if (!el || !f || !box) return;
      if (!el.classList.contains('is-scrub')) { el.classList.remove('is-story'); story.current.p = 0; return; }
      const fr = fr0 as SFrame;
      story.current.p = p;
      el.style.setProperty('--sp', want.toFixed(4));
      const inStory = p > 0.002;
      el.classList.toggle('is-story', inStory);
      if (!inStory) return;
      // reads first: the active caption's box (labels and the console must stay clear of it)
      const sr = stage.current!.getBoundingClientRect();
      const day = DAYS.findIndex(([a, b]) => p >= a && p < b);
      const capEl = day >= 0 ? el.querySelectorAll<HTMLElement>('.st-day')[day] : null;
      const cr = capEl?.getBoundingClientRect();
      const cap = cr && cr.width ? [cr.left - sr.left - 16, cr.top - sr.top - 16, cr.right - sr.left + 16, cr.bottom - sr.top + 16] : null;
      const underCap = (x: number, y: number) => !!cap && x + 90 > cap[0]! && x - 90 < cap[2]! && y + 80 > cap[1]! && y < cap[3]!;
      f.place((fr.face as number[][]).map((q) => at(q)), 1, 1);
      const [fc, look] = afiAt(p);
      f.face(fc);
      f.look(look ? at(fr[look] as number[]) : null);
      // day captions (by the picture's progress, so text and image change together)
      el.querySelectorAll<HTMLElement>('.st-day').forEach((n, k) => n.classList.toggle('is-on', k === day));
      // Aftory's installed-base view on the console in the set: live states from the beats
      const con = scr.current;
      let conBox: number[] | null = null;
      if (con && fr.P) {
        const q = fr.P.q.map((c) => at(c)) as Pt[];
        con.style.transform = quadMatrix(CON_W, CON_H, q);
        con.style.setProperty('--p', p.toFixed(3));
        // whenever the screen is in the picture, also when the camera has it partly past the edge
        // (the view is cut with its screen, as a real one would be; an empty screen reads as broken)
        const xs = q.map((c) => c[0]), ys = q.map((c) => c[1]);
        const inFrame = Math.max(...xs) > 0.15 * sw && Math.min(...xs) < 0.85 * sw && Math.max(...ys) > 0.15 * sh && Math.min(...ys) < 0.85 * sh;
        const on = p > 0.04 && inFrame;
        con.classList.toggle('is-on', on);
        if (on) conBox = [Math.min(...q.map((c) => c[0])), Math.min(...q.map((c) => c[1])), Math.max(...q.map((c) => c[0])), Math.max(...q.map((c) => c[1]))];
        // racks, the workstation and Afi in front of the console hide that part of the screen
        const occ = (fr.PO ?? []).filter((poly) => poly.length > 2);
        const clip = clipEl.current;
        if (clip) {
          const key = `${i}:${sw}x${sh}`;
          if (clip.dataset.k !== key) {
            clip.dataset.k = key;
            clip.style.maskImage = clip.style.webkitMaskImage = occ.length ? occMask(sw, sh, occ.map((poly) => poly.map((c) => at(c)))) : 'none';
          }
        }
        let dk = 0;
        DAYS.forEach(([a], k) => { if (p >= a) dk = k; });
        setConsole(con, beats[dk]!.day, KEYS.map((_, n) => stateAt(p, n)));
      }
      // the caption moves to the part of its column the console leaves free (never over it):
      // the three places are computed from the column, not from where the caption is now
      const capBox = el.querySelector<HTMLElement>('.st-cap');
      if (capBox && cap) {
        const h = cap[3]! - cap[1]!, colL = cap[0]!, colR = cap[2]!;
        const free = (y0: number, y1: number) => !conBox || !(conBox[0]! < colR && conBox[2]! > colL && conBox[1]! < y1 && conBox[3]! > y0);
        const mid: [number, number] = [sh * 0.5 - h * 0.4, sh * 0.5 + h * 0.6];
        const low: [number, number] = [sh - Math.max(40, sh * 0.08) - h, sh - Math.max(40, sh * 0.08)];
        const high: [number, number] = [NAV + Math.max(24, sh * 0.05), NAV + Math.max(24, sh * 0.05) + h];
        const pos = free(...mid) ? 'mid' : free(...low) ? 'low' : free(...high) ? 'high' : 'low';
        if (capBox.dataset.pos !== pos) capBox.dataset.pos = pos;
      }
      // labels on the installations: state from the beats, version
      const show = p >= 0.2;
      KEYS.forEach((k, n) => {
        const node = box.querySelector<HTMLElement>(`.st-node--${k}`);
        if (!node) return;
        const [x, y] = at(fr[k] as number[]);
        node.style.transform = `translate3d(${x.toFixed(1)}px, ${y.toFixed(1)}px, 0)`;
        // only for an installation inside the picture (a label cut by the window edge is not shown)
        const inView = x > 80 && x < sw - 80 && y > NAV + 8 && y < sh - 90;
        node.classList.toggle('is-on', show && inView && labelOn(p, k) && !underCap(x, y));
        const { st, ver } = stateAt(p, n);
        if (node.dataset.st !== st) {
          node.dataset.st = st;
          node.querySelectorAll<HTMLElement>('[data-s]').forEach((s) => { s.hidden = s.dataset.s !== st; });
        }
        const v = node.querySelector('.st-ver');
        if (v && v.textContent !== ver) v.textContent = ver;
      });
      const rel = box.querySelector<HTMLElement>('.st-rel');
      if (rel) {
        const [x, y] = at(fr.rel as number[]);
        rel.style.transform = `translate3d(${x.toFixed(1)}px, ${y.toFixed(1)}px, 0)`;
        rel.classList.toggle('is-on', p >= 0.26 && p < 0.4 && !underCap(x, y - 24));
      }
    },
  });

  // ---------- the hero intro (time-based, once)
  useEffect(() => {
    const el = stage.current, v = video.current, f = face.current, s = svg.current;
    if (!el || !v || !f || !s) return;
    const reduced = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    const saveData = (navigator as Navigator & { connection?: { saveData?: boolean } }).connection?.saveData === true;
    let frame = 0, raf = 0, idle = 0, blinked = false, done = false;
    // keep video, image and overlay on one crop; the overlay works in stage px
    let sw = 1, sh = 1, crop = cover(FW, FH, 1, 1), tr = B0, fw = FW;
    const atH = (q: readonly number[]): [number, number] => {
      const x = 0.5 + (q[0]! - 0.5) * (BASE_A / tr.aspect);
      return [((x * fw - crop.x) / crop.w) * sw, ((q[1]! * FH - crop.y) / crop.h) * sh];
    };
    const cellPx = (i: number) => atH(HF[i]!.cell);
    const layout = () => {
      const r = el.getBoundingClientRect();
      sw = r.width || 1; sh = r.height || 1;
      tr = hTrack(sw / sh); fw = FH * tr.aspect;
      if (PHONE(sw, sh)) {
        // the band starts a little above the end of the copy: the top of the frame is dark ceiling
        const st = sec.current?.querySelector('.hero__status') ?? sec.current?.querySelector('.cta');
        const k = sw / (0.66 * fw);
        heroBandTop = st ? st.getBoundingClientRect().bottom - r.top - 0.08 * FH * k : -1;
      }
      const fx = heroFx(sw, sh), fy = heroFy(sw, sh, fw, FH), fz = heroFz(sw, sh, fw, FH);
      crop = cover(fw, FH, sw, sh, fx, fy, fz);
      // zoomed out (phones): the poster and the video are laid as the band itself
      const k = sw / crop.w;
      el.style.setProperty('--mx', `${(-crop.x * k).toFixed(1)}px`);
      el.style.setProperty('--my', `${(-crop.y * k).toFixed(1)}px`);
      el.style.setProperty('--mw', `${(fw * k).toFixed(1)}px`);
      el.style.setProperty('--mh', `${(FH * k).toFixed(1)}px`);
      s.setAttribute('viewBox', `0 0 ${sw.toFixed(1)} ${sh.toFixed(1)}`);
      el.style.setProperty('--fx', `${fx * 100}%`);
      el.style.setProperty('--fy', `${fy * 100}%`);
      if (inHero()) show(frame);
    };
    const inHero = () => story.current.p <= 0.002;
    const show = (i: number) => {
      frame = Math.max(0, Math.min(LAST, i));
      if (inHero()) f.place(HF[frame]!.face.map((q) => atH(q)), 1, 1);
    };
    const cue = (sec: number) => {
      if (!inHero()) return;
      f.face(sec < 1.55 ? 'sleep' : sec < 2.55 ? 'idle' : sec < 3.4 ? 'happy' : 'idle');
      if (sec > 1.6 && !blinked) { f.blink(); blinked = true; }
      f.look(sec > 2.05 ? cellPx(frame) : null);
    };
    // the shared pointer (director): Afi looks at it once the intro is over, in the hero only
    let offP: (() => void) | null = null;
    const onMove = (x: number, y: number) => {
      if (!done || !inHero()) return;
      const r = el.getBoundingClientRect();
      f.look([((x + 1) / 2) * window.innerWidth - r.left, ((y + 1) / 2) * window.innerHeight - r.top]);
    };
    const settle = () => {
      done = true;
      story.current.intro = false;
      show(LAST);
      if (inHero()) { f.face('idle'); f.look(cellPx(LAST)); }
      if (reduced) return;
      const next = () => { idle = window.setTimeout(() => { if (!document.hidden) f.blink(); next(); }, 2800 + Math.random() * 3600); };
      next();
      offP = onPointer(onMove);
    };
    const finalStill = () => {
      const im = img.current;
      im?.parentElement?.querySelectorAll('source').forEach((so) => {
        const t = HT[Number(so.dataset.track)] ?? B0;
        so.srcset = hSet(t, 'end', so.type === 'image/avif' ? 'avif' : 'webp');
      });
      if (im) im.srcset = hSet(B0, 'end', 'webp');
      settle();
    };

    layout();
    show(0);
    f.face('sleep');
    const ro = new ResizeObserver(layout);
    ro.observe(el);
    const cleanup = () => {
      ro.disconnect(); done = true; cancelAnimationFrame(raf);
      window.clearTimeout(idle); offP?.();
    };
    if (reduced || saveData) { finalStill(); return cleanup; }

    type VF = HTMLVideoElement & { requestVideoFrameCallback?: (cb: (now: number, m: { mediaTime: number }) => void) => number };
    const vv = v as VF;
    const tick = (sec: number) => { show(Math.round(sec * FPS)); cue(sec); };
    const loop = () => {
      if (done) return;
      if (vv.requestVideoFrameCallback) vv.requestVideoFrameCallback((_, m) => { tick(m.mediaTime); loop(); });
      else raf = requestAnimationFrame(() => { tick(v.currentTime); loop(); });
    };
    const onPlaying = () => { el.classList.add('is-playing'); loop(); };
    const onEnded = () => { settle(); cue(3.0); window.setTimeout(() => { if (inHero()) f.face('idle'); }, 900); };
    v.addEventListener('playing', onPlaying, { once: true });
    v.addEventListener('ended', onEnded, { once: true });
    // start the intro after the page has loaded, so it never competes with LCP;
    // a page opened mid-story skips it
    let started = 0;
    const start = () => {
      if (!inHero()) { finalStill(); return; }
      const canAv1 = v.canPlayType('video/webm; codecs="av01.0.05M.08"') === 'probably';
      // the width that covers the stage at the screen's density (at most 2x), from the current track
      const need = Math.max(sw, sh * tr.aspect) * Math.min(window.devicePixelRatio || 1, 2);
      v.src = `${BASE}hero/${tr.dir}/intro-${hWidth(tr, need)}.${canAv1 ? 'webm' : 'mp4'}`;
      v.play().catch(finalStill);
    };
    if (document.readyState === 'complete') started = window.setTimeout(start, 60);
    else window.addEventListener('load', () => { started = window.setTimeout(start, 60); }, { once: true });
    return () => { cleanup(); window.clearTimeout(started); v.removeEventListener('playing', onPlaying); v.removeEventListener('ended', onEnded); };
  }, []);

  return (
    <section className="cine" id="top" ref={sec} aria-labelledby="hero-title">
      <div className="cine__pin">
        <div className="hero3__stage" ref={stage} role="img" aria-label={t.hero.sceneLabel}>
          <picture>
            <source media="(prefers-reduced-motion: reduce)" srcSet={hSet(B0, 'end', 'avif')} sizes="(max-width: 899.98px) 160vw, 100vw" type="image/avif" />
            <source media="(prefers-reduced-motion: reduce)" srcSet={hSet(B0, 'end', 'webp')} sizes="(max-width: 899.98px) 160vw, 100vw" type="image/webp" />
            {HT.map((t, i) => (['avif', 'webp'] as const).map((ext) => (
              <source key={`${t.dir}-${ext}`} data-track={i} media={hMedia(i)} srcSet={hSet(t, 'poster', ext)}
                sizes={t === B0 ? '(max-width: 899.98px) 160vw, 100vw' : '100vw'} type={`image/${ext}`} />
            )))}
            <img ref={img} src={`${BASE}hero/${B0.dir}/poster-${hWidth(B0, 1600)}.webp`} srcSet={hSet(B0, 'poster', 'webp')} sizes="(max-width: 899.98px) 160vw, 100vw" alt="" width={FW} height={FH} fetchPriority="high" />
          </picture>
          <video ref={video} muted playsInline preload="none" aria-hidden="true" tabIndex={-1} disablePictureInPicture />
          <canvas ref={cv} className="cine__cv" aria-hidden="true" />
          <svg ref={svg} className="hero3__over" viewBox={`0 0 ${FW} ${FH}`} preserveAspectRatio="none" aria-hidden="true">
            <AfiFace ref={face} />
          </svg>
          <div className="st-clip" ref={clipEl} aria-hidden="true">
            <div className="st-screen" ref={scr} style={{ width: CON_W, height: CON_H }}><ConsoleView t={t} /><i className="scene__sheen" /></div>
          </div>
          <div className="st-labels" ref={lab} aria-hidden="true">
            <div className="st-rel"><span className="mono">4.2.1</span></div>
            {KEYS.map((k, n) => (
              <div key={k} className={`st-node st-node--${k}`} data-st="">
                <b>{d.nodes[n]}</b>
                <span className="st-ver mono">4.2.0</span>
                {(['unknown', 'pending', 'fixed', 'affected', 'stale'] as const).map((s) => (
                  <span key={s} data-s={s} className={`st-state st-state--${s}`} hidden><StatusIcon state={s} />{d.stamp[s]}</span>
                ))}
              </div>
            ))}
          </div>
        </div>
        <div className="hero3__copy">
          <div className="hero3__text">{title}</div>
        </div>
        <div className="st-cap" aria-hidden="true">
          {d.steps.map((s, i) => (
            <div key={i} className="st-day">
              <p className="st-day__n mono">{d.day} <b>{beats[i]!.day}</b></p>
              <h3>{s.title}</h3>
              <p>{s.body}</p>
            </div>
          ))}
        </div>
      </div>
      <span id="story" className="cine__anchor" aria-hidden="true" />
    </section>
  );
}
