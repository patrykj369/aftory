// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Brand marks shared with the public site (web/site/src/components/Wordmark.tsx, AfiFigure.tsx):
// the "aftory" wordmark with Afi Peak peeking over the "o", used across the whole system.
// Afi geometry is the canonical assets/afi.svg; the idle face is the only face the product uses.
import { useEffect, useId, useRef } from 'react';
import afiRaw from '../../../../assets/afi.svg?raw';

const AFI_BODY = /<path d="([^"]+)"/.exec(afiRaw)?.[1] ?? '';
const INK = '#0b1220';

// Occasional blink on a timer (Web Animations API): nothing ticks between blinks,
// and nothing moves for people who prefer reduced motion.
function useBlink(on: boolean) {
  const ref = useRef<SVGGElement | null>(null);
  useEffect(() => {
    const eyes = ref.current;
    if (!on || !eyes || typeof eyes.animate !== 'function') return;
    if (window.matchMedia?.('(prefers-reduced-motion: reduce)').matches) return;
    let timer = 0;
    const next = () => {
      timer = window.setTimeout(() => {
        if (!document.hidden) {
          eyes.animate([{ transform: 'scaleY(1)' }, { transform: 'scaleY(0.1)', offset: 0.5 }, { transform: 'scaleY(1)' }], {
            duration: 170,
          });
        }
        next();
      }, 2600 + Math.random() * 3400);
    };
    next();
    return () => window.clearTimeout(timer);
  }, [on]);
  return ref;
}

export function AfiFigure({ blink = false }: { blink?: boolean }) {
  const shadeId = useId();
  const eyes = useBlink(blink);
  return (
    <svg viewBox="0 0 160 160" className="afig" aria-hidden="true" focusable="false">
      <defs>
        <linearGradient id={shadeId} x1="0" y1="0" x2="0" y2="1">
          <stop offset="0.45" stopColor="#000000" stopOpacity="0" />
          <stop offset="1" stopColor="#000000" stopOpacity="0.18" />
        </linearGradient>
      </defs>
      <path d={AFI_BODY} fill="var(--accent)" />
      <path d={AFI_BODY} fill={`url(#${shadeId})`} />
      <g ref={eyes} className="afig__eyes" fill={INK}>
        <rect x="57" y="73" width="11" height="19" rx="5.5" />
        <rect x="92" y="73" width="11" height="19" rx="5.5" />
      </g>
    </svg>
  );
}

export function Wordmark({ blink = true, className = '' }: { blink?: boolean; className?: string }) {
  return (
    <span className={`wm ${className}`} aria-label="aftory" role="img">
      <span aria-hidden="true">
        aft
        <span className="wm__o">
          o
          <span className="wm__peek">
            <span className="wm__afi">
              <AfiFigure blink={blink} />
            </span>
          </span>
        </span>
        ry
      </span>
    </span>
  );
}
