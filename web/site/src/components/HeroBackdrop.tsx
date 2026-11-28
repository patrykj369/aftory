// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Hero scenery: a slow aurora, a faint perspective floor, a planet-like
// horizon the product window rests on, and evidence chips that float beside
// the headline. Everything is CSS-driven; the pointer only adds parallax.
import { useEffect, useRef } from 'react';
import type { Copy } from '../i18n';
import { StatusIcon } from './Status';
import { useReducedMotion } from '../hooks/motion';

export default function HeroBackdrop() {
  const ref = useRef<HTMLDivElement | null>(null);
  const reduced = useReducedMotion();
  useEffect(() => {
    const host = ref.current?.parentElement;
    if (!host || reduced) return;
    let raf = 0, tx = 0, ty = 0, x = 0, y = 0;
    const loop = () => {
      x += (tx - x) * 0.06; y += (ty - y) * 0.06;
      host.style.setProperty('--px', x.toFixed(3));
      host.style.setProperty('--py', y.toFixed(3));
      raf = Math.abs(tx - x) + Math.abs(ty - y) > 0.001 ? requestAnimationFrame(loop) : 0;
    };
    const on = (e: PointerEvent) => {
      tx = e.clientX / window.innerWidth - 0.5;
      ty = e.clientY / window.innerHeight - 0.5;
      if (!raf) raf = requestAnimationFrame(loop);
    };
    window.addEventListener('pointermove', on, { passive: true });
    return () => { window.removeEventListener('pointermove', on); if (raf) cancelAnimationFrame(raf); };
  }, [reduced]);

  return (
    <div className="hb" ref={ref} aria-hidden="true">
      <div className="hb__aurora"><i /><i /><i /></div>
      <div className="hb__floor" />
    </div>
  );
}

export function HeroHorizon() {
  return <div className="horizon2" aria-hidden="true"><div className="horizon2__planet"><i /></div></div>;
}

export function HeroChips({ t }: { t: Copy }) {
  return (
    <div className="hchips" aria-hidden="true">
      {t.hero.chips.map(([state, node, label], i) => (
        <span key={i} className={`hchip hchip--${i}`}>
          <span className="hchip__in">
            <span className={`hchip__icon status--${state}`}><StatusIcon state={state as never} /></span>
            <span className="hchip__node mono">{node}</span>
            <span className="hchip__label">{label}</span>
          </span>
        </span>
      ))}
    </div>
  );
}
