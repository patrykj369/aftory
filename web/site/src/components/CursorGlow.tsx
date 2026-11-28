// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Soft light that follows the cursor across dark sections (mouse only).
import { useEffect, useRef } from 'react';
import { useReducedMotion } from '../hooks/motion';

export default function CursorGlow() {
  const ref = useRef<HTMLDivElement | null>(null);
  const reduced = useReducedMotion();
  useEffect(() => {
    const el = ref.current;
    if (!el || reduced || !window.matchMedia('(pointer: fine)').matches) return;
    let raf = 0, x = -500, y = -500, tx = x, ty = y;
    const loop = () => {
      x += (tx - x) * 0.12; y += (ty - y) * 0.12;
      el.style.transform = `translate(${x - 300}px, ${y - 300}px)`;
      raf = Math.abs(tx - x) + Math.abs(ty - y) > 0.5 ? requestAnimationFrame(loop) : 0;
    };
    const on = (e: PointerEvent) => { tx = e.clientX; ty = e.clientY; el.style.opacity = '1'; if (!raf) raf = requestAnimationFrame(loop); };
    window.addEventListener('pointermove', on, { passive: true });
    return () => { window.removeEventListener('pointermove', on); if (raf) cancelAnimationFrame(raf); };
  }, [reduced]);
  return <div className="cursor-glow" ref={ref} aria-hidden="true" />;
}
