// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The canonical Afi Peak with the official faces as separate layers, both from
// the one source assets/mascot/afi.json (PSCP-074, docs/65); the SVG files in
// assets/ are generated from it too. The parent picks the face with
// data-face="<face>"; only that layer shows.
import { createElement, useEffect, useRef, type Ref } from 'react';
import afi from '../../../../assets/mascot/afi.json';

type Shape = [string, Record<string, string>];
const faces = afi.faces as unknown as Record<string, Shape[]>;
export const AFI_BODY = afi.body;
export type Face = 'idle' | 'happy' | 'wink' | 'focus' | 'shock' | 'sad' | 'sleep' | 'sus';
export const FACES = Object.keys(faces) as Face[];
const INK = '#0b1220';
const camel = (k: string) => k.replace(/-([a-z])/g, (_, c: string) => c.toUpperCase());

/** The shapes of one face, with 'ink' replaced by the given colour. */
export function FaceShapes({ face, ink = INK }: { face: Face; ink?: string }) {
  return (
    <>
      {(faces[face] ?? []).map(([tag, attrs], i) =>
        createElement(tag, { key: i, ...Object.fromEntries(Object.entries(attrs).map(([k, v]) => [camel(k), v === 'ink' ? ink : v])) }),
      )}
    </>
  );
}

// Random blinks on a timer (Web Animations API), so nothing ticks between
// blinks. Used where no parent drives the eyes.
export function useBlink(on: boolean) {
  const ref = useRef<SVGGElement | null>(null);
  useEffect(() => {
    const e = ref.current;
    if (!on || !e || window.matchMedia('(prefers-reduced-motion: reduce)').matches) return;
    let timer = 0;
    const next = () => {
      timer = window.setTimeout(() => {
        if (!document.hidden) e.animate([{ transform: 'scaleY(1)' }, { transform: 'scaleY(0.1)', offset: 0.5 }, { transform: 'scaleY(1)' }], { duration: 170 });
        next();
      }, 2600 + Math.random() * 3400);
    };
    next();
    return () => window.clearTimeout(timer);
  }, [on]);
  return ref;
}

export default function AfiFigure({ eyesRef, shadeId, blink = false, at }: { eyesRef?: Ref<SVGGElement>; shadeId: string; blink?: boolean; at?: { x: number; y: number; size: number } }) {
  const own = useBlink(blink);
  // `at` places the figure inside another SVG (viewBox units) instead of as a block.
  return (
    <svg viewBox="0 0 160 160" className="afig" {...(at ? { x: at.x, y: at.y, width: at.size, height: at.size } : {})}>
      <defs>
        <linearGradient id={shadeId} x1="0" y1="0" x2="0" y2="1">
          <stop offset="0.45" stopColor="#000000" stopOpacity="0" />
          <stop offset="1" stopColor="#000000" stopOpacity="0.18" />
        </linearGradient>
      </defs>
      <path d={AFI_BODY} fill="#80b5ff" />
      <path d={AFI_BODY} fill={`url(#${shadeId})`} />
      <g ref={own} className="afig__blink"><g ref={eyesRef} className="afig__eyes">
        <AfiFaces />
      </g></g>
    </svg>
  );
}

/** The official faces as layers; the nearest [data-face] ancestor picks the one that shows. */
export function AfiFaces({ prefix = 'afig__face', only = FACES }: { prefix?: string; only?: Face[] }) {
  return (
    <>
      {only.map((f) => (
        <g key={f} className={`${prefix} ${prefix}--${f}`} fill={INK}>
          <FaceShapes face={f} />
        </g>
      ))}
    </>
  );
}
