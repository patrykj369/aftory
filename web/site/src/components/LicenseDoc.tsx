// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The license as one number. A giant zero (what noncommercial use costs) with
// Afi sitting inside it. Pointing at it brings a dollar sign out from behind
// the zero; moving the pointer makes the zero and the dollar drift and orbit
// around each other, a little irregularly, while Afi grows and the colours
// get brighter. Next to it the free uses, taken from the permitted purposes of
// PolyForm Noncommercial 1.0.0 (LICENSE.md), as a wallet of cards: pointing at
// a card (or focusing or tapping it) pulls it out of the wallet so it can be
// read. One small line says that commercial use needs a separate license; the
// full text is one link away. With reduced motion nothing drifts or orbits.
import { useEffect, useRef, useState } from 'react';
import { Building2, Code2, FlaskConical, Heart, type LucideIcon } from 'lucide-react';
import type { Copy, Lang } from '../i18n';
import AfiFigure from './AfiFigure';

const ICONS: Record<string, LucideIcon> = { learn: FlaskConical, hobby: Heart, org: Building2, code: Code2 };

/** The zero follows the pointer with a spring; the dollar orbits it. Only transforms are written, once per frame, and only until things settle. */
function useOrbit(fig: React.RefObject<HTMLElement | null>, live: boolean) {
  const pointer = useRef({ x: 0.3, y: -0.2 });
  const state = useRef({ x: 0, y: 0, r: 0, a: Math.PI, ux: 0, uy: 0, sc: 1 });
  useEffect(() => {
    const el = fig.current;
    if (!el) return;
    const onMove = (e: PointerEvent) => {
      const b = el.getBoundingClientRect();
      pointer.current = {
        x: Math.max(-1, Math.min(1, ((e.clientX - b.left) / b.width) * 2 - 1)),
        y: Math.max(-1, Math.min(1, ((e.clientY - b.top) / b.height) * 2 - 1)),
      };
    };
    el.addEventListener('pointermove', onMove);
    return () => el.removeEventListener('pointermove', onMove);
  }, [fig]);
  useEffect(() => {
    const el = fig.current;
    if (!el || window.matchMedia('(prefers-reduced-motion: reduce)').matches) return;
    const zero = el.querySelector<HTMLElement>('.ld-zero__tilt')!;
    const usd = el.querySelector<HTMLElement>('.ld-zero__usd')!;
    const s = state.current;
    const t0 = performance.now();
    let raf = 0;
    const frame = (now: number) => {
      const t = (now - t0) / 1000 + 0.4;
      const w = el.clientWidth;
      const { x: nx, y: ny } = pointer.current;
      // the zero leans towards the pointer and keeps a slow, irregular sway
      const tx = live ? nx * 0.05 * w + Math.sin(t * 1.3) * 0.012 * w : 0;
      const ty = live ? ny * 0.04 * w + Math.cos(t * 1.7) * 0.01 * w : 0;
      const tr = live ? nx * 7 + Math.sin(t * 0.9) * 2.5 : 0;
      s.x += (tx - s.x) * 0.08; s.y += (ty - s.y) * 0.08; s.r += (tr - s.r) * 0.08;
      // the dollar orbits: the pointer pushes it round, and it keeps turning on its own
      if (live) s.a += (Math.PI + nx * 1.1 + ny * 0.5 + t * 0.55 - s.a) * 0.06;
      // an ellipse around the zero (it is taller than wide), centred a little to the left so the
      // dollar stays clear of the text; on the far side it passes behind the zero, like a moon
      const k = 1 + Math.sin(t * 2.1) * 0.04;
      const ux = live ? (-0.08 + Math.cos(s.a) * 0.62 * k) * w : 0, uy = live ? Math.sin(s.a) * 0.78 * k * w : 0;
      const behind = live && Math.cos(s.a) > 0.25;
      usd.style.zIndex = behind ? '0' : '2';
      s.sc += ((behind ? 0.78 : 1) - s.sc) * 0.12;
      s.ux += (ux - s.ux) * 0.1; s.uy += (uy - s.uy) * 0.1;
      zero.style.transform = `translate(${s.x.toFixed(1)}px, ${s.y.toFixed(1)}px) rotate(${s.r.toFixed(2)}deg)`;
      usd.style.transform = `translate(${(s.x + s.ux).toFixed(1)}px, ${(s.y + s.uy).toFixed(1)}px) scale(${s.sc.toFixed(3)}) rotate(${(live ? s.r * -1.6 + Math.sin(t * 1.1) * 8 : 0).toFixed(2)}deg)`;
      const settled = !live && Math.abs(s.x) + Math.abs(s.y) + Math.abs(s.r) + Math.abs(s.ux) + Math.abs(s.uy) < 0.5;
      if (settled) { s.a = Math.PI; zero.style.transform = ''; usd.style.transform = ''; raf = 0; return; }
      raf = requestAnimationFrame(frame);
    };
    raf = requestAnimationFrame(frame);
    return () => { if (raf) cancelAnimationFrame(raf); };
  }, [fig, live]);
}

function Wallet({ L }: { L: Copy['licDoc'] }) {
  const [on, setOn] = useState<number | null>(null);
  return (
    <div className="ld-wallet" data-open={on === null ? undefined : ''} onPointerLeave={(e) => { if (e.pointerType === 'mouse') setOn(null); }}>
      <ul className="ld-wallet__cards">
        {L.free.map(([k, h, b], i) => {
          const Icon = ICONS[k] ?? Heart;
          return (
            <li key={k} className={`ld-card ld-card--${i}`} style={{ '--i': i } as React.CSSProperties} data-on={on === i ? '' : undefined}>
              <button
                type="button"
                aria-expanded={on === i}
                onPointerEnter={(e) => { if (e.pointerType === 'mouse') setOn(i); }}
                onFocus={(e) => { if (e.currentTarget.matches(':focus-visible')) setOn(i); }}
                onBlur={() => setOn((v) => (v === i ? null : v))}
                onClick={() => setOn((v) => (v === i ? null : i))}
              >
                <span className="ld-card__top"><span className="ld-card__ico" aria-hidden="true"><Icon size={18} strokeWidth={2} /></span><span className="ld-card__h">{h}</span></span>
                <span className="ld-card__b">{b}</span>
                <span className="ld-card__foot mono" aria-hidden="true"><span>PolyForm NC 1.0.0</span><b>0</b></span>
              </button>
            </li>
          );
        })}
      </ul>
      <div className="ld-wallet__pocket" aria-hidden="true"><span className="ld-wallet__hint mono">{L.hint}</span></div>
    </div>
  );
}

export default function LicenseDoc({ t, lang }: { t: Copy; lang: Lang }) {
  const L = t.licDoc;
  const fig = useRef<HTMLElement | null>(null);
  const [live, setLive] = useState(false);
  useOrbit(fig, live);
  return (
    <section id="license" className="ld" aria-labelledby="license-title">
      <div className="wrap ld__grid">
        <figure
          ref={fig}
          className="ld-zero"
          data-live={live ? '' : undefined}
          data-reveal
          aria-label={`0 · ${L.zero}`}
          onPointerEnter={(e) => { if (e.pointerType === 'mouse') setLive(true); }}
          onPointerLeave={(e) => { if (e.pointerType === 'mouse') setLive(false); }}
          onClick={() => setLive((v) => !v)}
        >
          <div className="ld-zero__stage">
            <span className="ld-zero__usd" aria-hidden="true"><span>$</span></span>
            <div className="ld-zero__tilt">
              <svg viewBox="0 0 320 420" className="ld-zero__svg" aria-hidden="true">
                <rect className="ld-zero__ring" x="34" y="34" width="252" height="352" rx="126" pathLength={1} />
              </svg>
              <div className="ld-zero__afi" aria-hidden="true">
                <span className="ld-zero__mag" data-face={live ? 'wink' : 'happy'}><AfiFigure shadeId="ldAfiShade" blink /></span>
              </div>
            </div>
          </div>
          <figcaption className="ld-zero__cap mono">{L.zero}</figcaption>
        </figure>

        <div className="ld__copy">
          <p className="ld__name mono">{t.zero.license}</p>
          <h2 id="license-title" className="ld__title">{L.title}</h2>
          <p className="ld__lead">{L.lead}</p>
          <Wallet L={L} />
          <p className="ld__paid"><span aria-hidden="true">*</span> {L.paid}</p>
          <div className="ld__more">
            <a className="btn btn--line" href={`./license.html?lang=${lang}`}>{t.zero.more} <span aria-hidden="true">→</span></a>
            <p className="ld__oss">{L.notOss}</p>
          </div>
        </div>
      </div>
    </section>
  );
}
