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
import heroAnchors from '../cinema/hero-anchors.json';
import { beats } from '../demo/story';
import { StatusIcon } from './Status';
import ConsoleView, { CON_W, CON_H, setConsole } from './ConsoleView';
import { quadMatrix, type Pt } from '../cinema/quad';

const FW = 1600, FH = 900;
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

// Story timeline (progress of the pinned section), matching render/story.py.
const DAYS: [number, number][] = [[0.21, 0.335], [0.335, 0.5], [0.5, 0.68], [0.68, 0.8], [0.8, 0.9]];
const END = 0.905;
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
  const sd = useRef<SDT | null>(null);
  useEffect(() => {
    if (!window.matchMedia('(min-width: 900px)').matches) return;
    let live = true;
    import('../cinema/story.json').then((m) => { if (live) sd.current = m.default as unknown as SDT; });
    return () => { live = false; };
  }, []);
  const d = t.days;

  // ---------- the story (pinned, scrubbed; large screens with motion only)
  useScrub({
    section: sec, stage, canvas: cv, n: SD_META.n, fw: SD_META.w, fh: SD_META.h, still: 0,
    url: (i) => `${BASE}story/f${String(i).padStart(3, '0')}.webp`,
    onFrame: (i, at, p) => {
      const el = sec.current, f = face.current, box = lab.current;
      if (!el || !f || !box) return;
      if (!el.classList.contains('is-scrub')) { el.classList.remove('is-story'); story.current.p = 0; return; }
      story.current.p = p;
      el.style.setProperty('--sp', p.toFixed(4));
      const inStory = p > 0.002;
      el.classList.toggle('is-story', inStory);
      if (!inStory) return;
      const fr = sd.current?.frames[i];
      if (!fr) return;
      // reads first: the stage size and the active caption's box (labels must not sit under it)
      const sr = stage.current!.getBoundingClientRect();
      const day = DAYS.findIndex(([a, b]) => p >= a && p < b);
      const capEl = day >= 0 ? el.querySelectorAll<HTMLElement>('.st-day')[day] : el.querySelector<HTMLElement>('.st-end');
      const cr = capEl?.getBoundingClientRect();
      const cap = cr && cr.width ? [cr.left - sr.left - 16, cr.top - sr.top - 16, cr.right - sr.left + 16, cr.bottom - sr.top + 16] : null;
      const underCap = (x: number, y: number) => !!cap && x + 90 > cap[0]! && x - 90 < cap[2]! && y + 80 > cap[1]! && y < cap[3]!;
      f.place(fr.face as number[][], FW, FH);
      const [fc, look] = afiAt(p);
      f.face(fc);
      f.look(look ? [(fr[look] as number[])[0]! * FW, (fr[look] as number[])[1]! * FH] : null);
      // day captions
      el.querySelectorAll<HTMLElement>('.st-day').forEach((n, k) => n.classList.toggle('is-on', k === day));
      el.querySelector('.st-end')?.classList.toggle('is-on', p >= END);
      // Aftory's installed-base view on the console in the set: live states from the beats
      const con = scr.current;
      if (con && fr.P) {
        const q = fr.P.q.map((c) => at(c)) as Pt[];
        con.style.transform = quadMatrix(CON_W, CON_H, q);
        con.style.setProperty('--p', p.toFixed(3));
        // only while the whole screen is in the frame: a screen cut by the edge reads as a glitch
        const inFrame = q.every(([x, y]) => x > -0.02 * sr.width && x < 1.02 * sr.width && y > -0.02 * sr.height && y < 1.02 * sr.height);
        con.classList.toggle('is-on', p > 0.04 && inFrame);
        // racks, the workstation and Afi in front of the console hide that part of the screen
        const occ = (fr.PO ?? []).filter((poly) => poly.length > 2);
        const clip = clipEl.current;
        if (clip) {
          const key = `${i}:${sr.width}x${sr.height}`;
          if (clip.dataset.k !== key) {
            clip.dataset.k = key;
            clip.style.maskImage = clip.style.webkitMaskImage = occ.length ? occMask(sr.width, sr.height, occ.map((poly) => poly.map((c) => at(c)))) : 'none';
          }
        }
        let dk = 0;
        DAYS.forEach(([a], k) => { if (p >= a) dk = k; });
        setConsole(con, beats[dk]!.day, KEYS.map((_, n) => stateAt(p, n)));
      }
      // labels on the installations: state from the beats, version
      const show = p >= 0.2;
      KEYS.forEach((k, n) => {
        const node = box.querySelector<HTMLElement>(`.st-node--${k}`);
        if (!node) return;
        const [x, y] = at(fr[k] as number[]);
        node.style.transform = `translate3d(${x.toFixed(1)}px, ${y.toFixed(1)}px, 0)`;
        node.classList.toggle('is-on', show && labelOn(p, k) && !underCap(x, y));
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
        rel.classList.toggle('is-on', p >= 0.26 && p < 0.4);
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
    const cellPx = (i: number): [number, number] => [HF[i]!.cell[0]! * FW, HF[i]!.cell[1]! * FH];
    const fxy = () => (el.getBoundingClientRect().width / el.getBoundingClientRect().height < 1.25 ? 0.64 : 0.5);

    // keep video, image and overlay on one crop
    const layout = () => {
      const r = el.getBoundingClientRect();
      const fx = fxy();
      const c = cover(FW, FH, r.width, r.height, fx, 0.5);
      s.setAttribute('viewBox', `${c.x.toFixed(1)} ${c.y.toFixed(1)} ${c.w.toFixed(1)} ${c.h.toFixed(1)}`);
      el.style.setProperty('--fx', `${fx * 100}%`);
    };
    const inHero = () => story.current.p <= 0.002;
    const show = (i: number) => {
      frame = Math.max(0, Math.min(LAST, i));
      if (inHero()) f.place(HF[frame]!.face, FW, FH);
    };
    const cue = (sec: number) => {
      if (!inHero()) return;
      f.face(sec < 1.55 ? 'sleep' : sec < 2.55 ? 'idle' : sec < 3.4 ? 'happy' : 'idle');
      if (sec > 1.6 && !blinked) { f.blink(); blinked = true; }
      f.look(sec > 2.05 ? cellPx(frame) : null);
    };
    const onMove = (e: PointerEvent) => {
      if (!done || !inHero()) return;
      const r = el.getBoundingClientRect();
      const c = cover(FW, FH, r.width, r.height, fxy(), 0.5);
      f.look([c.x + ((e.clientX - r.left) / r.width) * c.w, c.y + ((e.clientY - r.top) / r.height) * c.h]);
    };
    const settle = () => {
      done = true;
      story.current.intro = false;
      show(LAST);
      if (inHero()) { f.face('idle'); f.look(cellPx(LAST)); }
      if (reduced) return;
      const next = () => { idle = window.setTimeout(() => { if (!document.hidden) f.blink(); next(); }, 2800 + Math.random() * 3600); };
      next();
      window.addEventListener('pointermove', onMove, { passive: true });
    };
    const finalStill = () => {
      const im = img.current;
      im?.parentElement?.querySelectorAll('source').forEach((so) => {
        so.srcset = so.type === 'image/avif' ? `${BASE}hero/end.avif` : `${BASE}hero/end.webp`;
        so.removeAttribute('sizes');
      });
      if (im) { im.removeAttribute('sizes'); im.srcset = `${BASE}hero/end.webp`; }
      settle();
    };

    layout();
    show(0);
    f.face('sleep');
    const ro = new ResizeObserver(layout);
    ro.observe(el);
    const cleanup = () => {
      ro.disconnect(); done = true; cancelAnimationFrame(raf);
      window.clearTimeout(idle); window.removeEventListener('pointermove', onMove);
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
      const small = window.matchMedia('(max-width: 899.98px)').matches;
      const canAv1 = v.canPlayType('video/webm; codecs="av01.0.05M.08"') === 'probably';
      v.src = `${BASE}hero/intro${small ? '-960' : ''}.${canAv1 ? 'webm' : 'mp4'}`;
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
            <source media="(prefers-reduced-motion: reduce)" srcSet={`${BASE}hero/end.avif`} type="image/avif" />
            <source media="(prefers-reduced-motion: reduce)" srcSet={`${BASE}hero/end.webp`} type="image/webp" />
            <source srcSet={`${BASE}hero/poster-960.avif 960w, ${BASE}hero/poster.avif 1600w`} sizes="(max-width: 899.98px) 160vw, 100vw" type="image/avif" />
            <img ref={img} src={`${BASE}hero/poster.webp`} srcSet={`${BASE}hero/poster-960.webp 960w, ${BASE}hero/poster.webp 1600w`} sizes="(max-width: 899.98px) 160vw, 100vw" alt="" width={FW} height={FH} fetchPriority="high" />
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
          <div className="st-end">
            <p className="st-end__row"><span className="st-end__n st-end__n--pub">{t.journey.pub[1]}</span><span>{t.journey.pub[0]}<em>{t.journey.pub[2]}</em></span></p>
            <p className="st-end__neq" aria-hidden="true">≠</p>
            <p className="st-end__row"><span className="st-end__n">{t.journey.conf[1]}</span><span>{t.journey.conf[0]}<em>{t.journey.conf[2]}</em></span></p>
          </div>
        </div>
      </div>
      <span id="story" className="cine__anchor" aria-hidden="true" />
    </section>
  );
}
