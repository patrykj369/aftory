// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// A field of Afi Peaks whose eyes follow the cursor. The body geometry is read
// from the canonical assets/afi.svg so the silhouette never drifts.
import { useEffect, useRef } from 'react';
import afiRaw from '../../../../assets/afi.svg?raw';
import { useReducedMotion } from '../hooks/motion';

const BODY = /<path d="([^"]+)"/.exec(afiRaw)?.[1] ?? '';
const FILLS = ['#D1EE91', '#9DDBB4', '#A9C6EF', '#E9C583', '#FFAAA3', '#D1EE91', '#B0B8C4'];

export default function AfiField({ cols = 12, rows = 4 }: { cols?: number; rows?: number }) {
  const ref = useRef<HTMLDivElement | null>(null);
  const reduced = useReducedMotion();

  useEffect(() => {
    const root = ref.current;
    if (!root || reduced) return;
    const afis = Array.from(root.querySelectorAll<HTMLElement>('.afi'));
    let mx = -9999, my = -9999, raf = 0, auto = 0, pointer = false;
    const update = () => {
      raf = 0;
      if (!pointer) {
        auto += 0.012;
        const r = root.getBoundingClientRect();
        mx = r.left + r.width * (0.5 + 0.4 * Math.cos(auto));
        my = r.top + r.height * (0.5 + 0.35 * Math.sin(auto * 1.3));
      }
      for (const a of afis) {
        const r = a.getBoundingClientRect();
        const cx = r.left + r.width / 2, cy = r.top + r.height / 2;
        const dx = mx - cx, dy = my - cy;
        const d = Math.hypot(dx, dy) || 1;
        const k = Math.min(1, d / 160);
        a.style.setProperty('--ex', `${(dx / d) * 7 * k}px`);
        a.style.setProperty('--ey', `${(dy / d) * 6 * k}px`);
        const near = Math.max(0, 1 - d / 220);
        a.style.setProperty('--near', near.toFixed(3));
        a.classList.toggle('is-happy', near > 0.55);
      }
      if (!pointer) raf = requestAnimationFrame(update);
    };
    const onMove = (e: PointerEvent) => {
      pointer = true;
      mx = e.clientX; my = e.clientY;
      if (!raf) raf = requestAnimationFrame(update);
    };
    const onLeave = () => { pointer = false; if (!raf) raf = requestAnimationFrame(update); };
    const io = new IntersectionObserver(([e]) => {
      if (e?.isIntersecting) { if (!raf) raf = requestAnimationFrame(update); }
      else if (raf) { cancelAnimationFrame(raf); raf = 0; }
    });
    io.observe(root);
    root.addEventListener('pointermove', onMove);
    root.addEventListener('pointerleave', onLeave);
    return () => {
      io.disconnect();
      root.removeEventListener('pointermove', onMove);
      root.removeEventListener('pointerleave', onLeave);
      if (raf) cancelAnimationFrame(raf);
    };
  }, [reduced]);

  const cells = Array.from({ length: cols * rows }, (_, i) => i);
  return (
    <div className="afifield" ref={ref} aria-hidden="true" style={{ '--cols': cols } as React.CSSProperties}>
      {cells.map((i) => {
        const fill = FILLS[(i * 5 + Math.floor(i / cols)) % FILLS.length];
        return (
          <span className="afi" key={i} style={{ '--delay': `${(i % 9) * 0.37}s`, '--bob': `${(i % 5) * 0.23}s` } as React.CSSProperties}>
            <svg viewBox="0 0 160 160">
              <path d={BODY} fill={fill} />
              <g className="afi__eyes" fill="#22281d">
                <rect x="57" y="73" width="11" height="19" rx="5.5" />
                <rect x="92" y="73" width="11" height="19" rx="5.5" />
              </g>
              <g className="afi__smile" fill="none" stroke="#22281d" strokeWidth="6" strokeLinecap="round">
                <path d="M54 82 Q62 66 70 82 M90 82 Q98 66 106 82" />
              </g>
            </svg>
          </span>
        );
      })}
    </div>
  );
}
