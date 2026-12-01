// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The canonical Afi Peak (assets/afi.svg) with the official faces from
// assets/mascot/*.svg as separate layers. The parent picks the face with
// data-face="idle|sleep|happy|wink|sus|focus|shock"; only that layer shows.
import { useEffect, useRef, type Ref } from 'react';
import afiRaw from '../../../../assets/afi.svg?raw';

export const AFI_BODY = /<path d="([^"]+)"/.exec(afiRaw)?.[1] ?? '';
export type Face = 'idle' | 'sleep' | 'happy' | 'wink' | 'sus' | 'focus' | 'shock';
const INK = '#0b1220';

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
export function AfiFaces() {
  return (
    <>
      <g className="afig__face afig__face--idle" fill={INK}><rect x="57" y="73" width="11" height="19" rx="5.5" /><rect x="92" y="73" width="11" height="19" rx="5.5" /></g>
      <g className="afig__face afig__face--sleep" fill="none" stroke={INK} strokeWidth="4" strokeLinecap="round"><path d="M54 82 Q62 90 70 82 M90 82 Q98 90 106 82" /></g>
      <g className="afig__face afig__face--happy" fill="none" stroke={INK} strokeLinecap="round"><path d="M54 82 Q62 66 70 82 M90 82 Q98 66 106 82" strokeWidth="6" /><path d="M75 92 Q80 99 85 92" strokeWidth="3" /></g>
      <g className="afig__face afig__face--wink" fill={INK}><rect x="57" y="73" width="11" height="19" rx="5.5" /><path d="M91 82 Q98 74 105 82" fill="none" stroke={INK} strokeWidth="5" strokeLinecap="round" /></g>
      <g className="afig__face afig__face--sus" fill={INK}><rect x="56" y="78" width="12" height="11" rx="4" /><rect x="92" y="70" width="12" height="20" rx="5" /><path d="M51 73 L72 76" fill="none" stroke={INK} strokeWidth="4" strokeLinecap="round" /></g>
      <g className="afig__face afig__face--focus" fill={INK}><path d="M52 72 L72 78 M88 78 L108 72" fill="none" stroke={INK} strokeWidth="4" strokeLinecap="round" /><rect x="57" y="79" width="11" height="13" rx="4" /><rect x="92" y="79" width="11" height="13" rx="4" /></g>
      <g className="afig__face afig__face--shock" fill={INK}><ellipse cx="62" cy="81" rx="9" ry="12" /><ellipse cx="98" cy="81" rx="9" ry="12" /><circle cx="80" cy="103" r="5" /></g>
    </>
  );
}
