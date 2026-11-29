// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// License, said with one number. A giant zero sits behind two slabs of fake
// frosted glass (each slab holds a pre-blurred copy of the zero, so no
// backdrop-filter is needed) and a magnifying lens follows the cursor. Every
// moving part is a transform; blurred layers are rasterised once.
// The facts below are a summary of PolyForm Noncommercial 1.0.0; the full,
// unmodified text lives on license.html.
import { useEffect, useRef } from 'react';
import type { Copy, Lang } from '../i18n';
import { useReducedMotion } from '../hooks/motion';
import SplitTitle from './SplitTitle';

const LENS = 110; // lens radius in px
const ZOOM = 1.55;

function Digit({ className }: { className: string }) {
  return <span className={`zero__digit ${className}`} aria-hidden="true">0</span>;
}

export default function ZeroLicense({ t, lang }: { t: Copy; lang: Lang }) {
  const stage = useRef<HTMLDivElement | null>(null);
  const reduced = useReducedMotion();
  const z = t.zero;

  useEffect(() => {
    const el = stage.current;
    if (!el || reduced || !window.matchMedia('(pointer: fine)').matches) return;
    const lens = el.querySelector<HTMLElement>('.zero__lens');
    const inner = el.querySelector<HTMLElement>('.zero__lensinner');
    const glow = el.querySelector<HTMLElement>('.zero__glow');
    if (!lens || !inner || !glow) return;
    let raf = 0, tx = 0, ty = 0, x = 0, y = 0, w = 1, h = 1;
    const frame = () => {
      x += (tx - x) * 0.2; y += (ty - y) * 0.2;
      lens.style.transform = `translate3d(${(x - LENS).toFixed(1)}px, ${(y - LENS).toFixed(1)}px, 0)`;
      inner.style.transform = `translate3d(${LENS}px, ${LENS}px, 0) scale(${ZOOM}) translate3d(${(-x).toFixed(1)}px, ${(-y).toFixed(1)}px, 0)`;
      glow.style.transform = `translate3d(${((x / w - 0.5) * -40).toFixed(1)}px, ${((y / h - 0.5) * -30).toFixed(1)}px, 0)`;
      raf = Math.abs(tx - x) + Math.abs(ty - y) > 0.3 ? requestAnimationFrame(frame) : 0;
    };
    const onMove = (e: PointerEvent) => {
      const r = el.getBoundingClientRect();
      w = r.width; h = r.height;
      tx = e.clientX - r.left; ty = e.clientY - r.top;
      if (!el.classList.contains('is-lens')) { x = tx; y = ty; el.classList.add('is-lens'); }
      if (!raf) raf = requestAnimationFrame(frame);
    };
    const onLeave = () => el.classList.remove('is-lens');
    el.addEventListener('pointermove', onMove);
    el.addEventListener('pointerleave', onLeave);
    return () => {
      el.removeEventListener('pointermove', onMove);
      el.removeEventListener('pointerleave', onLeave);
      if (raf) cancelAnimationFrame(raf);
    };
  }, [reduced]);

  return (
    <section id="license" className="section zero-sec" aria-labelledby="license-title">
      <div className="wrap zero">
        <div className="zero__stage" ref={stage} data-reveal>
          <Digit className="zero__glow" />
          <Digit className="zero__main" />
          <span className="zero__glass zero__glass--a" aria-hidden="true"><span className="zero__ghostwrap"><Digit className="zero__ghost" /></span></span>
          <span className="zero__glass zero__glass--b" aria-hidden="true"><span className="zero__ghostwrap"><Digit className="zero__ghost" /></span></span>
          <span className="zero__lens" aria-hidden="true"><span className="zero__lensinner"><Digit className="zero__main zero__main--lens" /></span></span>
          <span className="zero__unit">{z.unit}</span>
          <span className="zero__hint mono" aria-hidden="true">{z.hint}</span>
        </div>
        <div className="zero__copy">
          <p className="zero__license mono">{z.license}</p>
          <SplitTitle id="license-title" text={z.title} />
          <dl className="zero__facts">
            {z.facts.map(([k, v], i) => (
              <div key={i} className={`zero__fact${i === z.facts.length - 1 ? ' zero__fact--paid' : ''}`} data-reveal style={{ '--d': `${i * 90}ms` } as React.CSSProperties}>
                <dt>{k}</dt>
                <dd>{v}</dd>
              </div>
            ))}
          </dl>
          <a className="btn btn--glass zero__more" href={`./license.html?lang=${lang}`}>{z.more} <span aria-hidden="true">→</span></a>
        </div>
      </div>
    </section>
  );
}
