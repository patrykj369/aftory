// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Brand marks shared with the public site (web/site/src/components/Wordmark.tsx, AfiFigure.tsx):
// the "aftory" wordmark with Afi Peak peeking over the "o", used across the whole system.
// Afi geometry comes from the one source assets/mascot/afi.json (PSCP-074, docs/65), like the site and the
// exported SVG files; the idle face is the only face the product uses (docs/13 §7).
import { createElement, useEffect, useId, useRef } from 'react';
import afi from '../../../../assets/mascot/afi.json';

type Shape = [string, Record<string, string>];
export const AFI_BODY = afi.body;
const INK = '#0b1220';
const IDLE = afi.faces.idle as unknown as Shape[];
const camel = (k: string) => k.replace(/-([a-z])/g, (_, c: string) => c.toUpperCase());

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
      timer = window.setTimeout(
        () => {
          if (!document.hidden) {
            eyes.animate([{ transform: 'scaleY(1)' }, { transform: 'scaleY(0.1)', offset: 0.5 }, { transform: 'scaleY(1)' }], {
              duration: 170,
            });
          }
          next();
        },
        2600 + Math.random() * 3400,
      );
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
      <path d={AFI_BODY} fill="var(--afi-color)" />
      <path d={AFI_BODY} fill={`url(#${shadeId})`} />
      <g ref={eyes} className="afig__eyes" fill={INK}>
        {IDLE.map(([tag, attrs], i) =>
          createElement(tag, { key: i, ...Object.fromEntries(Object.entries(attrs).map(([k, v]) => [camel(k), v === 'ink' ? INK : v])) }),
        )}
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
