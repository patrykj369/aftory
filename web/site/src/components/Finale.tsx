// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The closing wall of Afis, back by request and restyled for this page: a field
// of Afi Peaks in the brand colours whose eyes follow the cursor (the ones
// close to it smile), with a clearing in the middle that holds the message and
// the download. No glass and no blur over the moving field: the clearing is a
// set of Afis left out of the field, so the text sits on the plain background.
// One rAF writes CSS variables only for Afis whose look actually changes, and
// one timer blinks a random Afi now and then; both stop when the field leaves
// the view. With reduced motion the Afis just sit.
// The first time the field scrolls into view, the Afis fall in from above,
// bottom rows first, land with a small squash and settle into their rows
// (one Web Animation per Afi on its inner SVG, transform only).
// The faces react to the pointer only, never to a security state.
import { useEffect, useRef } from 'react';

/** Afis drop in from the top once, row by row from the bottom, and land in their places. */
function useAfiDrop(root: React.RefObject<HTMLDivElement | null>) {
  useEffect(() => {
    const el = root.current;
    if (!el || window.matchMedia('(prefers-reduced-motion: reduce)').matches || !('IntersectionObserver' in window)) return;
    el.classList.add('is-wait');
    const io = new IntersectionObserver(([e]) => {
      if (!e?.isIntersecting) return;
      io.disconnect();
      const afis = Array.from(el.querySelectorAll<HTMLElement>('.afi'));
      const top = el.getBoundingClientRect().top;
      const rows = new Map<number, number>();
      afis.forEach((a) => { const y = Math.round(a.getBoundingClientRect().top - top); if (!rows.has(y)) rows.set(y, rows.size); });
      const n = rows.size;
      afis.forEach((a) => {
        if (a.offsetParent === null || getComputedStyle(a).opacity === '0') return;
        const svg = a.querySelector('svg');
        if (!svg) return;
        const y = a.getBoundingClientRect().top - top;
        const row = rows.get(Math.round(y)) ?? 0;
        const fall = y + a.offsetHeight + 60 + Math.random() * 220;
        const rot = (Math.random() - 0.5) * 50;
        const delay = (n - 1 - row) * 150 + Math.random() * 260;
        svg.animate([
          { transform: `translateY(${-fall}px) rotate(${rot}deg)`, easing: 'cubic-bezier(.5,0,.9,.5)' },
          { transform: 'translateY(0) rotate(0deg) scale(1.1, 0.82)', offset: 0.7, easing: 'cubic-bezier(.2,.7,.4,1)' },
          { transform: 'translateY(-9%) scale(0.96, 1.05)', offset: 0.85, easing: 'cubic-bezier(.5,0,.6,1)' },
          { transform: 'none' },
        ], { duration: 950 + Math.random() * 300, delay, fill: 'backwards' });
      });
      el.classList.remove('is-wait');
    }, { threshold: 0.25 });
    io.observe(el);
    return () => io.disconnect();
  }, [root]);
}
import { Download } from 'lucide-react';
import type { Copy } from '../i18n';
import { AFI_BODY } from './AfiFigure';
import { DOWNLOAD_URL } from '../links';

const FILLS = ['#D1EE91', '#9DDBB4', '#A9C6EF', '#E9C583', '#FFAAA3', '#D1EE91', '#B0B8C4'];
const COLS = 15, ROWS = 6;

function useAfiEyes(root: React.RefObject<HTMLDivElement | null>) {
  useEffect(() => {
    const el = root.current;
    if (!el || window.matchMedia('(prefers-reduced-motion: reduce)').matches) return;
    const afis = Array.from(el.querySelectorAll<HTMLElement>('.afi'));
    let mx = 0, my = 0, raf = 0, auto = 0, pointer = false, visible = false;
    // Centres measured once and on resize, so a frame reads layout once and then only writes.
    let centres: { x: number; y: number }[] = [];
    const measure = () => {
      const base = el.getBoundingClientRect();
      centres = afis.map((a) => { const r = a.getBoundingClientRect(); return { x: r.left - base.left + r.width / 2, y: r.top - base.top + r.height / 2 }; });
    };
    const last = afis.map(() => ({ ex: 99, ey: 99, near: 9 }));
    // Work in field coordinates: scrolling moves the field and the pointer together with it
    // in auto mode, so nothing needs rewriting while the page scrolls.
    let frame = 0;
    const update = () => {
      raf = 0;
      let lx: number, ly: number;
      if (pointer) {
        const base = el.getBoundingClientRect();
        lx = mx - base.left; ly = my - base.top;
      } else {
        // Nobody points: an invisible point drifts slowly over the field so the wall stays alive.
        if (++frame % 2) { if (visible) raf = requestAnimationFrame(update); return; }
        auto += 0.02;
        lx = el.clientWidth * (0.5 + 0.42 * Math.cos(auto));
        ly = el.clientHeight * (0.5 + 0.38 * Math.sin(auto * 1.3));
      }
      for (let i = 0; i < afis.length; i++) {
        const c = centres[i];
        if (!c) continue;
        const dx = lx - c.x, dy = ly - c.y;
        const d = Math.hypot(dx, dy) || 1;
        const k = Math.min(1, d / 160);
        const ex = (dx / d) * 7 * k, ey = (dy / d) * 6 * k;
        const near = Math.max(0, 1 - d / 220);
        const prev = last[i]!;
        if (Math.abs(prev.ex - ex) < 0.3 && Math.abs(prev.ey - ey) < 0.3 && Math.abs(prev.near - near) < 0.02) continue;
        last[i] = { ex, ey, near };
        const a = afis[i]!;
        a.style.setProperty('--ex', `${ex.toFixed(1)}px`);
        a.style.setProperty('--ey', `${ey.toFixed(1)}px`);
        a.style.setProperty('--near', near.toFixed(2));
        a.classList.toggle('is-happy', near > 0.55);
      }
      if (!pointer && visible) raf = requestAnimationFrame(update);
    };
    const kick = () => { if (!raf && visible) raf = requestAnimationFrame(update); };
    // Blinks: one random Afi at a time on a timer (WAAPI, 170 ms), instead of ninety looping CSS animations.
    let blinkT = 0;
    const blink = () => {
      blinkT = window.setTimeout(() => {
        if (visible && !document.hidden) {
          const eyes = afis[Math.floor(Math.random() * afis.length)]?.querySelectorAll('.afi__eyes rect');
          eyes?.forEach((e) => e.animate([{ transform: 'scaleY(1)' }, { transform: 'scaleY(0.1)', offset: 0.5 }, { transform: 'scaleY(1)' }], { duration: 170 }));
        }
        blink();
      }, 180 + Math.random() * 420);
    };
    blink();
    const onMove = (e: PointerEvent) => { pointer = true; mx = e.clientX; my = e.clientY; kick(); };
    const onLeave = () => { pointer = false; kick(); };
    measure();
    const ro = new ResizeObserver(measure);
    ro.observe(el);
    const io = new IntersectionObserver(([e]) => {
      visible = !!e?.isIntersecting;
      if (visible) { measure(); kick(); } else if (raf) { cancelAnimationFrame(raf); raf = 0; }
    });
    io.observe(el);
    const zone = el.parentElement!;
    zone.addEventListener('pointermove', onMove);
    zone.addEventListener('pointerleave', onLeave);
    return () => {
      io.disconnect(); ro.disconnect();
      zone.removeEventListener('pointermove', onMove);
      zone.removeEventListener('pointerleave', onLeave);
      if (raf) cancelAnimationFrame(raf);
      clearTimeout(blinkT);
    };
  }, [root]);
}

export default function Finale({ t }: { t: Copy }) {
  const field = useRef<HTMLDivElement | null>(null);
  const F = t.final;
  useAfiEyes(field);
  useAfiDrop(field);
  const cells = Array.from({ length: COLS * ROWS }, (_, i) => i);
  // The clearing for the message: Afis inside an ellipse around the centre are left out and
  // the ones at its rim fade. Done per Afi (opacity), not with a mask, so a moving eye repaints
  // one small Afi instead of the whole masked field.
  const fade = (i: number) => {
    const dx = ((i % COLS) + 0.5) / COLS - 0.5, dy = (Math.floor(i / COLS) + 0.5) / ROWS - 0.5;
    const r = Math.hypot(dx / 0.36, dy / 0.46);
    return r < 0.78 ? 0 : r < 1.05 ? (r - 0.78) / 0.27 : 1;
  };
  return (
    <section className="fn" aria-labelledby="final-title">
      <div className="fn__field" ref={field} aria-hidden="true" style={{ '--cols': COLS } as React.CSSProperties}>
        {cells.map((i) => (
          <span className="afi" key={i} style={{ '--o': fade(i).toFixed(2) } as React.CSSProperties}>
            <svg viewBox="0 0 160 160">
              <path d={AFI_BODY} fill={FILLS[(i * 5 + Math.floor(i / COLS)) % FILLS.length]} />
              <g className="afi__eyes" fill="#22281d"><rect x="57" y="73" width="11" height="19" rx="5.5" /><rect x="92" y="73" width="11" height="19" rx="5.5" /></g>
              <g className="afi__smile" fill="none" stroke="#22281d" strokeWidth="6" strokeLinecap="round"><path d="M54 82 Q62 66 70 82 M90 82 Q98 66 106 82" /></g>
            </svg>
          </span>
        ))}
      </div>
      <div className="fn__copy">
        <h2 id="final-title" className="fn__title"><span>{F.title[0]}</span><span className="fn__accent">{F.title[1]}</span></h2>
        <p className="fn__body">{F.body}</p>
        <div className="cta">
          <a className="btn btn--primary btn--lg" href={DOWNLOAD_URL}><Download size={18} aria-hidden="true" /> {F.primary}</a>
          <a className="btn btn--line btn--lg" href="#faq">{F.secondary}</a>
        </div>
      </div>
    </section>
  );
}
