// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Afi as the page's guide. Once the hero scrolls away, Afi stays in the
// corner, says one line about the section in view and can take the visitor to
// the next one. Clicking Afi opens a small map of all sections.
//
// Brand rules (docs/13): one short observation in a simple bubble, canonical
// silhouette, faces from assets/mascot. Faces follow the conversation, never a
// security state. The bubble never covers content for long: it closes itself
// and can always be hidden. Motion: transform and opacity only, and nothing
// moves with prefers-reduced-motion.
import { useEffect, useRef, useState } from 'react';
import type { Copy } from '../i18n';
import AfiFigure, { type Face } from './AfiFigure';
import { useReducedMotion } from '../hooks/motion';

const SECTIONS: { id: string; sel: string; face: Face }[] = [
  { id: 'story', sel: '#story', face: 'sus' },
  { id: 'statement', sel: '.statement', face: 'idle' },
  { id: 'features', sel: '#features', face: 'happy' },
  { id: 'planner', sel: '#planner', face: 'focus' },
  { id: 'roles', sel: '#roles', face: 'wink' },
  { id: 'faq', sel: '#faq', face: 'wink' },
  { id: 'license', sel: '#license', face: 'happy' },
  { id: 'final', sel: '.final', face: 'wink' },
];
const AUTO_CLOSE = 5500;
const PAUSE = 650;

export default function Narrator({ t }: { t: Copy }) {
  const n = t.narrator;
  const reduced = useReducedMotion();
  const [shown, setShown] = useState(false);
  const [cur, setCur] = useState(-1);
  const [open, setOpen] = useState<'line' | 'map' | null>(null);
  const [talk, setTalk] = useState(0);
  const timer = useRef(0);
  const muted = useRef(false);

  // Show Afi only after the hero (where the big Afi lives) is out of view.
  useEffect(() => {
    // At the very bottom Afi goes home and peeks over the footer wordmark.
    const hero = document.getElementById('top');
    const home = document.querySelector('.footer__home');
    const vis = new Map<Element, boolean>();
    const io = new IntersectionObserver((entries) => {
      entries.forEach((e) => vis.set(e.target, e.isIntersecting));
      setShown(!(hero && vis.get(hero)) && !(home && vis.get(home)));
    }, { threshold: 0.08 });
    if (hero) io.observe(hero);
    if (home) io.observe(home);
    return () => io.disconnect();
  }, []);

  // The section that crosses the middle of the viewport is the current one.
  useEffect(() => {
    const els = SECTIONS.map((s) => document.querySelector(s.sel));
    const io = new IntersectionObserver((entries) => {
      for (const e of entries) {
        if (!e.isIntersecting) continue;
        const i = els.indexOf(e.target);
        if (i >= 0) setCur(i);
      }
    }, { rootMargin: '-48% 0px -48% 0px' });
    els.forEach((el) => el && io.observe(el));
    return () => io.disconnect();
  }, []);

  // A new section: Afi waits until the visitor pauses scrolling, says the
  // line once and closes the bubble by itself (or as soon as they move on).
  const pending = useRef(false);
  useEffect(() => { if (cur >= 0) pending.current = true; }, [cur]);
  useEffect(() => {
    if (!shown) return;
    let idle = 0, openedAt = -1;
    const say = () => {
      if (!pending.current || muted.current) return;
      pending.current = false;
      openedAt = window.scrollY;
      setOpen((o) => (o === 'map' ? o : 'line'));
      setTalk((k) => k + 1);
      window.clearTimeout(timer.current);
      timer.current = window.setTimeout(() => setOpen((o) => (o === 'line' ? null : o)), AUTO_CLOSE);
    };
    const onScroll = () => {
      window.clearTimeout(idle);
      idle = window.setTimeout(say, PAUSE);
      if (openedAt >= 0 && Math.abs(window.scrollY - openedAt) > 160) {
        openedAt = -1;
        setOpen((o) => (o === 'line' ? null : o));
      }
    };
    idle = window.setTimeout(say, PAUSE);
    window.addEventListener('scroll', onScroll, { passive: true });
    return () => { window.clearTimeout(idle); window.removeEventListener('scroll', onScroll); };
  }, [shown]);
  useEffect(() => () => window.clearTimeout(timer.current), []);
  useEffect(() => { if (!shown) setOpen(null); }, [shown]);
  const ownNow = SECTIONS[cur]?.id === 'story' || SECTIONS[cur]?.id === 'license';
  useEffect(() => { if (ownNow) setOpen(null); }, [ownNow]);

  const go = (i: number) => {
    const el = document.querySelector(SECTIONS[i]?.sel ?? '');
    el?.scrollIntoView({ behavior: reduced ? 'auto' : 'smooth', block: 'start' });
  };
  const toggle = () => {
    window.clearTimeout(timer.current);
    setOpen((o) => (o === 'map' ? null : 'map'));
    setTalk((k) => k + 1);
  };
  const hide = () => { window.clearTimeout(timer.current); muted.current = true; setOpen(null); };

  const sec = SECTIONS[cur];
  // Sections with their own Afi do not need a second one in the corner.
  const own = sec?.id === 'story' || sec?.id === 'license';
  const line = sec ? n.sections[sec.id] : undefined;
  const next = cur + 1 < SECTIONS.length ? cur + 1 : -1;

  return (
    <aside className={`narr${shown && !own ? ' is-shown' : ''}${open && !own ? ' is-open' : ''}`} aria-label={n.label} inert={!shown || own} data-face={open === 'map' ? 'happy' : sec?.face ?? 'idle'}>
      <div className="narr__bubble" inert={!open || own} aria-hidden={!open || own}>
        {open === 'map' ? (
          <nav aria-label={n.label}>
            <p className="narr__who mono">{n.label}</p>
            <ol className="narr__map">
              {SECTIONS.map((s, i) => (
                <li key={s.id}>
                  <button type="button" className={i === cur ? 'is-cur' : undefined} aria-current={i === cur ? 'true' : undefined}
                    onClick={() => { muted.current = false; go(i); setOpen(null); }}>
                    <span className="mono">{String(i + 1).padStart(2, '0')}</span>{n.sections[s.id]?.[1]}
                  </button>
                </li>
              ))}
            </ol>
          </nav>
        ) : (
          <>
            <p className="narr__who mono">{line?.[1]}</p>
            <p className="narr__line" key={talk}>{line?.[0]}</p>
            <div className="narr__actions">
              {next >= 0 && (
                <button type="button" className="narr__next" onClick={() => { muted.current = false; go(next); }}>
                  {n.next} <span aria-hidden="true">↓</span>
                </button>
              )}
              <button type="button" className="narr__close" onClick={hide}>{n.close}</button>
            </div>
          </>
        )}
      </div>
      <button type="button" className="narr__afi" onClick={toggle} aria-expanded={open === 'map'} aria-label={n.open}>
        <span className="narr__hop" key={reduced ? 0 : talk}>
          <AfiFigure shadeId="narrShade" blink={shown} />
        </span>
      </button>
    </aside>
  );
}
