// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The pointer on mouse and trackpad screens: a small light dot with a soft,
// slowly shimmering glow instead of the system cursor, everywhere on the page.
// It grows over things you can press, turns into a thin bar over text fields
// (the text caret itself stays) and shrinks while the button is held. Touch
// screens keep their own behaviour; reduced motion keeps the dot still.
import { useEffect, useRef } from 'react';

const PRESS = 'a[href], button, [role="button"], summary, label, select, input[type="checkbox"], input[type="radio"], input[type="range"], input[type="submit"], input[type="button"]';
const TYPE = 'textarea, input:not([type]), input[type="text"], input[type="email"], input[type="search"], input[type="number"], input[type="url"], [contenteditable="true"]';

export default function CursorDot() {
  const dot = useRef<HTMLDivElement | null>(null);
  useEffect(() => {
    const el = dot.current;
    const fine = window.matchMedia('(hover: hover) and (pointer: fine)');
    if (!el) return;
    let x = -100, y = -100, raf = 0, on = false;
    const root = document.documentElement;
    const paint = () => { raf = 0; el.style.transform = `translate3d(${x}px, ${y}px, 0)`; };
    const state = (t: EventTarget | null) => {
      const n = t instanceof Element ? t : null;
      const typing = !!n?.closest(TYPE);
      el.classList.toggle('is-text', typing);
      el.classList.toggle('is-press', !typing && !!n?.closest(PRESS));
    };
    const move = (e: PointerEvent) => {
      if (e.pointerType !== 'mouse') return;
      x = e.clientX; y = e.clientY;
      if (!on) { on = true; el.classList.add('is-on'); }
      if (!raf) raf = requestAnimationFrame(paint);
    };
    const over = (e: PointerEvent) => { if (e.pointerType === 'mouse') state(e.target); };
    const out = (e: MouseEvent) => { if (!e.relatedTarget) { on = false; el.classList.remove('is-on'); } };
    const down = (e: PointerEvent) => { if (e.pointerType === 'mouse') el.classList.add('is-down'); };
    const up = () => el.classList.remove('is-down');
    const hide = () => { on = false; el.classList.remove('is-on', 'is-down'); };
    const bind = () => {
      if (fine.matches) {
        root.classList.add('has-dot');
        window.addEventListener('pointermove', move, { passive: true });
        document.addEventListener('pointerover', over, { passive: true });
        document.addEventListener('mouseout', out, { passive: true });
        window.addEventListener('pointerdown', down, { passive: true });
        window.addEventListener('pointerup', up, { passive: true });
        window.addEventListener('blur', hide);
      } else unbind();
    };
    const unbind = () => {
      root.classList.remove('has-dot'); hide();
      window.removeEventListener('pointermove', move);
      document.removeEventListener('pointerover', over);
      document.removeEventListener('mouseout', out);
      window.removeEventListener('pointerdown', down);
      window.removeEventListener('pointerup', up);
      window.removeEventListener('blur', hide);
    };
    bind();
    fine.addEventListener('change', bind);
    return () => { fine.removeEventListener('change', bind); unbind(); if (raf) cancelAnimationFrame(raf); };
  }, []);
  return (
    <div ref={dot} className="cdot" aria-hidden="true">
      <i className="cdot__halo" /><i className="cdot__tint" /><i className="cdot__core" />
    </div>
  );
}
