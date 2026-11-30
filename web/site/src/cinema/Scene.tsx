// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// One panoramic product scene: a prerendered sequence scrubbed by scrolling
// (useScrub), with live HTML labels placed on anchors that Blender exported
// for every frame. The copy sits in the scene's dark area; each scene picks
// its own corner (`side`). Compact screens and reduced motion show the key
// frame with the labels in place.
import { useRef, type ReactNode } from 'react';
import { useScrub } from './useScrub';
import AfiFace, { type AfiFaceApi } from './AfiFace';
import { quadMatrix, type Pt } from './quad';

export interface SceneData { n: number; w: number; h: number; frames: Record<string, unknown>[] }
/** A live view laid on a rendered screen: `key` names a frame anchor {q: four corners} */
export interface Screen { key: string; w: number; h: number; node: ReactNode }
export interface Label { key: string; node: ReactNode; className?: string; /** visible from this progress (0..1) */ from?: number }

export default function Scene({ id, name, data, labels, screens = [], still, side = 'tl', tall = 220, children, aria, afi, labelledBy }: {
  id?: string; name: string; data: SceneData; labels: Label[]; screens?: Screen[]; still?: number; side?: 'tl' | 'tr' | 'bl' | 'br'; tall?: number; children: ReactNode; aria: string;
  /** draw Afi's face on the frames' `face` anchors, looking at the anchor named here (or ahead) */
  afi?: { look?: string };
  labelledBy?: string;
}) {
  const sec = useRef<HTMLElement | null>(null);
  const stage = useRef<HTMLDivElement | null>(null);
  const cv = useRef<HTMLCanvasElement | null>(null);
  const lab = useRef<HTMLDivElement | null>(null);
  const scr = useRef<HTMLDivElement | null>(null);
  const face = useRef<AfiFaceApi | null>(null);
  const base = `${import.meta.env.BASE_URL}cinema/${name}/`;
  const key = still ?? data.n - 1;
  useScrub({
    section: sec, stage, canvas: cv, n: data.n, fw: data.w, fh: data.h, still: key,
    url: (i) => `${base}f${String(i).padStart(3, '0')}.webp`,
    onFrame: (i, at, p) => {
      const f = data.frames[i];
      const box = lab.current;
      if (!f || !box) return;
      if (afi && face.current && f.face) {
        const pts = (f.face as number[][]).map((q) => at(q));
        face.current.place(pts, 1, 1);
        face.current.face('idle');
        const tgt = afi.look ? (f[afi.look] as number[] | undefined) : undefined;
        face.current.look(tgt ? at(tgt) : null);
      }
      screens.forEach((sc, k) => {
        const el = scr.current?.children[k] as HTMLElement | undefined;
        const a = f[sc.key] as { q: number[][] } | undefined;
        if (!el || !a) return;
        el.style.transform = quadMatrix(sc.w, sc.h, a.q.map((c) => at(c)) as Pt[]);
        el.style.setProperty('--p', p.toFixed(3));
        el.dataset.step = String(Math.min(9, Math.floor(p * 10)));
      });
      labels.forEach((l, k) => {
        const el = box.children[k] as HTMLElement | undefined;
        const a = f[l.key] as number[] | undefined;
        if (!el || !a) return;
        const [x, y] = at(a);
        el.style.transform = `translate3d(${x.toFixed(1)}px, ${y.toFixed(1)}px, 0)`;
        el.classList.toggle('is-on', p >= (l.from ?? 0));
      });
    },
  });
  return (
    <section ref={sec} id={id} aria-labelledby={labelledBy} className={`scene scene--${name}`} style={{ '--tall': `${tall}vh` } as React.CSSProperties}>
      <div className="scene__pin">
        <div className="scene__frame" ref={stage} role="img" aria-label={aria}>
          <img className="scene__still" src={`${base}key.webp`} alt="" width={data.w} height={data.h} loading="lazy" decoding="async" />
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
        <div className={`scene__copy scene__copy--${side}`}>{children}</div>
      </div>
    </section>
  );
}
