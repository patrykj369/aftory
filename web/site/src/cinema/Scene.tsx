// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// One product scene: a prerendered sequence scrubbed by scrolling (useScrub),
// full-bleed behind a pinned viewport, with live HTML labels and screens placed
// on anchors that Blender exported for every frame. The copy sits in a safe
// zone on one side of the stage (`side`); the picture is reframed (crop
// position) so that the scene's objects stay clear of it: the union of every
// anchored object over the whole sequence is kept out of the copy's column
// when the stage is narrower than the frame, and centred vertically when it is
// wider. A label that would still touch the copy is moved to its other side.
// Compact screens and reduced motion show the key frame with labels in place.
import { useEffect, useMemo, useRef, type ReactNode } from 'react';
import { onPointer } from './director';
import { useScrub, type Track, type FrameInfo } from './useScrub';
import { tracksFor } from './tracks';
import AfiFace, { type AfiFaceApi } from './AfiFace';
import { quadMatrix, type Pt } from './quad';

export interface SceneData { n: number; w: number; h: number; frames: Record<string, unknown>[] }
/** A live view laid on a rendered screen: `key` names a frame anchor {q: four corners} */
export interface Screen { key: string; w: number; h: number; node: ReactNode }
export interface Label { key: string; node: ReactNode; className?: string; /** visible from this progress (0..1) */ from?: number }

type Box = [number, number, number, number];
const hit = (a: Box, b: Box) => a[0] < b[2] && a[2] > b[0] && a[1] < b[3] && a[3] > b[1];

/** Normalised extent of every anchored object over all frames: [x0, y0, x1, y1]. */
function extent(frames: Record<string, unknown>[], keys: string[]): Box {
  let x0 = 1, y0 = 1, x1 = 0, y1 = 0;
  const add = (p: unknown) => {
    if (!Array.isArray(p) || typeof p[0] !== 'number') return;
    const [x, y] = p as number[];
    if (x! < -0.05 || x! > 1.05 || y! < -0.05 || y! > 1.05) return;
    x0 = Math.min(x0, x!); x1 = Math.max(x1, x!); y0 = Math.min(y0, y!); y1 = Math.max(y1, y!);
  };
  for (const f of frames) for (const k of keys) {
    const a = f[k] as { q?: number[][] } | number[] | number[][] | undefined;
    if (!a) continue;
    if (Array.isArray(a)) { if (Array.isArray(a[0])) (a as number[][]).forEach(add); else add(a); }
    else a.q?.forEach(add);
  }
  return x1 > x0 ? [x0, y0, x1, y1] : [0.4, 0.2, 0.9, 0.8];
}

export default function Scene({ id, name, data, tracks, labels, screens = [], still, side = 'tl', tall = 220, children, aria, afi, labelledBy }: {
  id?: string; name: string; data: SceneData; tracks?: Track[]; labels: Label[]; screens?: Screen[]; still?: number; side?: 'tl' | 'tr' | 'bl' | 'br'; tall?: number; children: ReactNode; aria: string;
  /** draw Afi's face on the frames' `face` anchors, looking at the anchor named here (or ahead) */
  afi?: { look?: string };
  labelledBy?: string;
}) {
  const sec = useRef<HTMLElement | null>(null);
  const stage = useRef<HTMLDivElement | null>(null);
  const cv = useRef<HTMLCanvasElement | null>(null);
  const lab = useRef<HTMLDivElement | null>(null);
  const scr = useRef<HTMLDivElement | null>(null);
  const copy = useRef<HTMLDivElement | null>(null);
  const face = useRef<AfiFaceApi | null>(null);
  const base = `${import.meta.env.BASE_URL}cinema/${name}`;
  const key = still ?? data.n - 1;
  const ext = useMemo(() => extent(data.frames, [...screens.map((s) => s.key), ...labels.map((l) => l.key), ...(afi ? ['face'] : [])]), [data, screens, labels, afi]);
  const ts = useMemo(() => tracks ?? tracksFor(name, data.w, data.h, data.frames), [tracks, name, data]);
  // the copy's column, in stage px (measured on resize)
  const cbox = useRef<Box | null>(null);
  const sizes = useRef<[number, number][]>([]);

  const left = side === 'tl' || side === 'bl';
  // the objects' extent in the current track's frame (a wide track shows the base frame in its centre)
  const extIn = (fw: number, fh: number): Box => {
    const k = data.w / data.h / (fw / fh);
    return [0.5 + (ext[0] - 0.5) * k, ext[1], 0.5 + (ext[2] - 0.5) * k, ext[3]];
  };
  const fx = (sw: number, sh: number, fw: number, fh: number) => {
    const s = Math.max(sw / fw, sh / fh), cw = sw / s;
    if (fw - cw < 1) return 0.5;
    const e = extIn(fw, fh);
    const c = cbox.current;
    const room = c ? (left ? c[2] + 32 : sw - c[0] + 32) / sw : 0.36;
    // keep the objects out of the copy's column, then as centred as that allows
    const fitR = (e[2] * fw - cw) / (fw - cw), fitL = (e[0] * fw) / (fw - cw);
    let x = Math.min(Math.max(0.5, fitR), fitL);
    if (left) x = Math.min(x, (e[0] * fw - room * cw) / (fw - cw));
    else x = Math.max(x, (e[2] * fw - (1 - room) * cw) / (fw - cw));
    return Math.min(1, Math.max(0, x));
  };
  const fy = (sw: number, sh: number, fw: number, fh: number) => {
    const s = Math.max(sw / fw, sh / fh), ch = sh / s;
    if (fh - ch < 1) return 0.5;
    const mid = ((ext[1] + ext[3]) / 2) * fh;
    return Math.min(1, Math.max(0, (mid - ch / 2) / (fh - ch)));
  };

  // the shared pointer: the whole set (picture and everything anchored to it) moves as one
  // layer, a few px against the copy, so depth reads without bending a flat image. Afi
  // follows the pointer only where the story gives it nothing to look at.
  const look = useRef<[number, number] | null>(null);
  useEffect(() => {
    const st = stage.current, cp = copy.current, el = sec.current;
    if (!st || !cp || !el) return;
    let on = false, blink = 0;
    const io = new IntersectionObserver(([e]) => { on = !!e?.isIntersecting; }, { rootMargin: '0px' });
    io.observe(el);
    const off = onPointer((x, y) => {
      if (!on) return;
      st.style.translate = `${(-x * 14).toFixed(2)}px ${(-y * 9).toFixed(2)}px`;
      cp.style.translate = `${(x * 4).toFixed(2)}px ${(y * 3).toFixed(2)}px`;
      if (afi && !afi.look && face.current) {
        const r = st.getBoundingClientRect();
        const p: [number, number] = [((x + 1) / 2) * window.innerWidth - r.left, ((y + 1) / 2) * window.innerHeight - r.top];
        look.current = p;
        face.current.look(p);
      }
    });
    if (afi) {
      const next = () => { blink = window.setTimeout(() => { if (on && !document.hidden) face.current?.blink(); next(); }, 2600 + Math.random() * 3800); };
      next();
    }
    return () => { off(); io.disconnect(); window.clearTimeout(blink); };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  useScrub({
    section: sec, stage, canvas: cv, n: data.n, still: key, tracks: ts, name, fx, fy,
    onFrame: ({ f, at, p, sw, sh, moved }: FrameInfo) => {
      const box = lab.current;
      if (!box) return;
      if (moved) {
        const st = stage.current!.getBoundingClientRect(), cr = copy.current?.getBoundingClientRect();
        cbox.current = cr && cr.width ? [cr.left - st.left, cr.top - st.top, cr.right - st.left, cr.bottom - st.top] : null;
        sizes.current = Array.from(box.children, (c) => [(c as HTMLElement).offsetWidth, (c as HTMLElement).offsetHeight]);
      }
      if (afi && face.current && f.face) {
        face.current.place((f.face as number[][]).map((q) => at(q)), 1, 1);
        face.current.face('idle');
        const tgt = afi.look ? (f[afi.look] as number[] | undefined) : undefined;
        face.current.look(tgt ? at(tgt) : look.current);
      }
      screens.forEach((sc, k) => {
        const el = scr.current?.children[k] as HTMLElement | undefined;
        const a = f[sc.key] as { q: number[][] } | undefined;
        if (!el || !a) return;
        el.style.transform = quadMatrix(sc.w, sc.h, a.q.map((c) => at(c)) as Pt[]);
        el.style.setProperty('--p', p.toFixed(3));
        el.dataset.step = String(Math.min(9, Math.floor(p * 10)));
      });
      const cb = cbox.current;
      labels.forEach((l, k) => {
        const el = box.children[k] as HTMLElement | undefined;
        const a = f[l.key] as number[] | undefined;
        if (!el || !a) return;
        let [x, y] = at(a);
        // labels hang centred under/over their anchor; if that box meets the copy, flip it to the far side
        const [w, h] = sizes.current[k] ?? [200, 60];
        let flip = false;
        if (cb && hit([x - w / 2, y - h - 14, x + w / 2, y + 14], [cb[0] - 12, cb[1] - 12, cb[2] + 12, cb[3] + 12])) {
          flip = true;
          x = left ? Math.max(x, cb[2] + 24 + w / 2) : Math.min(x, cb[0] - 24 - w / 2);
        }
        x = Math.min(sw - w / 2 - 8, Math.max(w / 2 + 8, x));
        y = Math.min(sh - 8, Math.max(h + 24, y));
        el.style.transform = `translate3d(${x.toFixed(1)}px, ${y.toFixed(1)}px, 0)`;
        el.classList.toggle('is-flip', flip);
        el.classList.toggle('is-on', p >= (l.from ?? 0));
      });
    },
  });
  return (
    <section ref={sec} id={id} aria-labelledby={labelledBy} className={`scene scene--${name} scene--${left ? 'l' : 'r'}`} style={{ '--tall': `${tall}vh` } as React.CSSProperties}>
      <div className="scene__pin">
        <div className="scene__frame" ref={stage} role="img" aria-label={aria}>
          <img className="scene__still" src={`${base}/key.webp`} alt="" width={data.w} height={data.h} loading="lazy" decoding="async" />
          <canvas ref={cv} className="scene__cv" aria-hidden="true" />
          {screens.length > 0 && (
            <div className="scene__screens" ref={scr} aria-hidden="true">
              {screens.map((sc) => <div key={sc.key} className="scene__scr" style={{ width: sc.w, height: sc.h }}>{sc.node}<i className="scene__sheen" /></div>)}
            </div>
          )}
          {afi && <svg className="scene__afi" aria-hidden="true"><AfiFace ref={face} /></svg>}
          <div className="scene__labels" ref={lab} aria-hidden="true">
            {labels.map((l) => <div key={l.key} className={`scene__lbl ${l.className ?? ''}`}>{l.node}</div>)}
          </div>
        </div>
        <div ref={copy} className={`scene__copy scene__copy--${side}`}>{children}</div>
      </div>
    </section>
  );
}
