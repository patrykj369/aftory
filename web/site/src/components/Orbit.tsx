// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Integrations as an orbit: metal plaques (prerendered, render/orbit.py) turn
// around the release module with Afi behind it (the module's label is live).
// Each plaque shows the rendered step that
// matches its place on the orbit, so the light on it changes as it turns, and
// it passes in front of and behind the core. The symbol and the name are live
// on top of the plaque. Pointing at a plaque, focusing it or tapping it stops
// the orbit, turns that plaque to face the viewer, draws its link to the
// release module and shows what that integration brings in; Afi looks at it
// and brightens. A tap or Enter pins the choice (Escape or a second tap
// releases it). Only the MVP integrations orbit;
// the planned ones are listed apart and marked as planned. With reduced
// motion the plaques stand still.
import { BASE_URL } from '../base';
import { useEffect, useRef, useState } from 'react';
import { Cpu, FileJson, FileSpreadsheet, Radar, Webhook, Workflow, type LucideIcon } from 'lucide-react';
import type { Copy } from '../i18n';
import { usePage } from '../page';
import coreData from '../cinema/orbit-core.json';
import { quadMatrix, type Pt } from '../cinema/quad';
import { ModuleLabel, MOD_SIZE } from './PanelViews';
import AfiFace, { type AfiFaceApi } from '../cinema/AfiFace';

const ICONS: LucideIcon[] = [FileJson, Radar, Workflow, Cpu, FileSpreadsheet, Webhook];
const BASE = `${BASE_URL}cinema/orbit/`;
const STEPS = 36;
// absolute, because a url() inside a custom property resolves against the stylesheet that uses it
const SHEET = new URL(`${BASE}plaque.webp`, window.location.href).href;
const PERIOD = 48; // seconds per turn

export default function Orbit({ t }: { t: Copy }) {
  const sc = t.scope;
  const { to } = usePage();
  const box = useRef<HTMLDivElement | null>(null);
  const face = useRef<AfiFaceApi | null>(null);
  const [hover, setHover] = useState<number | null>(null);
  const [pin, setPin] = useState<number | null>(null);
  const sel = pin ?? hover;
  const selRef = useRef<number | null>(null);
  selRef.current = sel;
  useEffect(() => { face.current?.face(sel === null ? 'idle' : 'happy'); }, [sel]);

  useEffect(() => {
    const el = box.current, f = face.current;
    if (!el || !f) return;
    f.place(coreData.face, coreData.w, coreData.h);
    f.face('idle');
    const plaques = Array.from(el.querySelectorAll<HTMLElement>('.orb__p'));
    const n = plaques.length;
    const reduced = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    let a = 0.35, raf = 0, last = 0, on = false;
    const lbl = el.querySelector<HTMLElement>('.orb__lbl');
    const link = el.querySelector<SVGLineElement>('.orb__link line');
    const place = () => {
      const r = el.getBoundingClientRect();
      // the module's live label on its face: the 4 rendered corners, in the cut-out's own box
      const cw = el.querySelector<HTMLElement>('.orb__corewrap');
      if (lbl && cw) {
        const w = cw.offsetWidth, h = cw.offsetHeight;
        lbl.style.transform = quadMatrix(MOD_SIZE.w, MOD_SIZE.h, coreData.M.q.map(([x, y]) => [x! * w, y! * h]) as Pt[]);
      }
      const rx = r.width * 0.42, ry = r.height * 0.17, cx = r.width / 2, cy = r.height * 0.56;
      let front = -1, best = -2;
      plaques.forEach((p, i) => {
        const th = a + (i / n) * Math.PI * 2;
        const c = Math.cos(th), sn = Math.sin(th);
        const sc2 = 0.78 + 0.26 * (c + 1) / 2;
        p.style.transform = `translate3d(${(cx + rx * sn).toFixed(1)}px, ${(cy + ry * c).toFixed(1)}px, 0) translate(-50%, -50%) scale(${sc2.toFixed(3)})`;
        p.style.zIndex = c > 0 ? '3' : '1';
        // which rendered step: the plaque faces outwards, so its turn equals its place on the orbit
        const deg = ((th * 180) / Math.PI) % 360;
        const step = Math.round(((deg + 360) % 360) / (360 / STEPS)) % STEPS;
        // the chosen plaque turns to face the viewer (step 0 is the plaque seen straight on)
        const st2 = selRef.current === i ? 0 : step;
        p.style.setProperty('--sx', `${(st2 % 6) * 20}%`);
        p.style.setProperty('--sy', `${Math.floor(st2 / 6) * 20}%`);
        p.style.setProperty('--face', (selRef.current === i ? 1 : Math.abs(c)).toFixed(3));
        p.style.setProperty('--dim', (0.55 + 0.45 * (c + 1) / 2).toFixed(3));
        if (c > best) { best = c; front = i; }
      });
      // Afi glances at the plaque passing in front, or at the one in focus
      const look = plaques[selRef.current ?? front];
      if (link) {
        const cw = el.querySelector<HTMLElement>('.orb__corewrap')!.getBoundingClientRect();
        const chosen = selRef.current !== null ? plaques[selRef.current] : null;
        if (chosen) {
          const pr = chosen.getBoundingClientRect();
          link.setAttribute('x1', (cw.left + cw.width / 2 - r.left).toFixed(1));
          link.setAttribute('y1', (cw.top + cw.height * 0.62 - r.top).toFixed(1));
          link.setAttribute('x2', (pr.left + pr.width / 2 - r.left).toFixed(1));
          link.setAttribute('y2', (pr.top + pr.height / 2 - r.top).toFixed(1));
        }
        link.parentElement!.classList.toggle('is-on', !!chosen);
      }
      if (look) {
        const r2 = look.getBoundingClientRect();
        const x = ((r2.left + r2.width / 2 - r.left) / r.width), y = ((r2.top + r2.height / 2 - r.top) / r.height);
        const img = el.querySelector('.orb__core') as HTMLElement;
        const ir = img.getBoundingClientRect();
        f.look([((r.left + x * r.width - ir.left) / ir.width) * coreData.w, ((r.top + y * r.height - ir.top) / ir.height) * coreData.h]);
      }
    };
    const tick = (now: number) => {
      raf = 0;
      if (!on) return;
      const dt = last ? Math.min(0.05, (now - last) / 1000) : 0;
      last = now;
      if (selRef.current === null) a += (dt * Math.PI * 2) / PERIOD;
      place();
      raf = requestAnimationFrame(tick);
    };
    const io = new IntersectionObserver(([e]) => {
      on = !!e?.isIntersecting && !reduced;
      last = 0;
      if (on && !raf) raf = requestAnimationFrame(tick);
    });
    io.observe(el);
    const ro = new ResizeObserver(place);
    // a choice made with the keyboard or a tap is applied at once, also with reduced motion
    el.addEventListener('orb:place', place);
    ro.observe(el);
    place();
    return () => { io.disconnect(); ro.disconnect(); cancelAnimationFrame(raf); el.removeEventListener('orb:place', place); };
  }, []);

  const desc = sel === null ? sc.orbitHint : sc.desc[sel]!;
  return (
    <section className="orb" id="integrations" aria-labelledby="orb-title">
      <div className="orb__head wrap">
        <h2 id="orb-title" className="orb__title">{sc.orbitTitle}</h2>
        <p className="orb__lead">{sc.orbitLead}</p>
      </div>
      <div className="orb__stage" ref={box}>
        <div className="orb__corewrap" style={{ aspectRatio: `${coreData.w} / ${coreData.h}` }}>
          <img className="orb__core" src={`${BASE}core.webp`} alt="" width={coreData.w} height={coreData.h} loading="lazy" decoding="async" />
          <div className="orb__lbl" style={{ width: MOD_SIZE.w, height: MOD_SIZE.h }} aria-hidden="true"><ModuleLabel t={t} /></div>
          <svg className="orb__face" viewBox={`0 0 ${coreData.w} ${coreData.h}`} aria-hidden="true"><AfiFace ref={face} /></svg>
        </div>
        <svg className="orb__link" aria-hidden="true"><line x1="0" y1="0" x2="0" y2="0" /></svg>
        <ul className="orb__list" aria-label={sc.mvp}>
          {sc.mvpItems.map((name, i) => {
            const Icon = ICONS[i] ?? Webhook;
            return (
              <li key={name} className="orb__p" style={{ '--sheet': `url(${SHEET})` } as React.CSSProperties}>
                <button type="button" aria-pressed={pin === i} aria-describedby="orb-desc"
                  onPointerEnter={(e) => { if (e.pointerType === 'mouse') setHover(i); }} onPointerLeave={() => setHover(null)}
                  onFocus={() => setHover(i)} onBlur={() => setHover(null)}
                  onClick={() => { setPin((p) => (p === i ? null : i)); requestAnimationFrame(() => box.current?.dispatchEvent(new Event('orb:place'))); }}
                  onKeyDown={(e) => { if (e.key === 'Escape') { setPin(null); setHover(null); } }}>
                  <span className="orb__face2"><Icon size={22} strokeWidth={1.6} aria-hidden="true" /><span>{name}</span></span>
                </button>
              </li>
            );
          })}
        </ul>
      </div>
      <p className="orb__desc wrap" id="orb-desc" aria-live="polite">{desc}</p>
      <p className="orb__later wrap"><span className="mono">{sc.later}</span> {sc.laterItems.join(' · ')}{sc.planned && <> <em className="mono">{sc.planned}</em></>}</p>
      <p className="orb__all wrap"><a href={to('functions')}>{t.footer.functions} <span aria-hidden="true">→</span></a></p>
    </section>
  );
}
