// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Evidence Gap Lab, shown the way it looks inside the product: a campaign's
// verification plan in an Aftory window. The real solver from
// src/demo/planner.ts runs on every change of budget, contact rule or preset:
// the checks it picks get ticked, excluded ones are struck through, gaps the
// plan covers say which check covers them (a plan is not proof), the rest stay
// outside the plan. "Approve plan" only reports the tasks it would create and
// says that no security state changed. Rows never move; only marks, colours
// and numbers do.
import { INSTALL_URL } from '../links';
import { useEffect, useId, useMemo, useRef, useState } from 'react';
import { FileCheck2, FileText, Megaphone, Package, Server, ShieldAlert, type LucideIcon } from 'lucide-react';
import type { Copy } from '../i18n';
import { demoActions, demoGaps, plan } from '../demo/planner';
import { useMotion } from '../motion/useMotion';
import SplitTitle from './SplitTitle';
import Wordmark from './Wordmark';

const NAV_ICONS: LucideIcon[] = [Package, Server, ShieldAlert, Megaphone, FileCheck2, FileText];

const MAX = 120;
type Scenario = { id: string; budget: number; contact: boolean };
const SCENARIOS: Scenario[] = [
  { id: 'tight', budget: 20, contact: true },
  { id: 'noContact', budget: 120, contact: false },
  { id: 'max', budget: 120, contact: true },
];

/** Animates a number in place (no React render per frame). */
function useCount(value: number) {
  const ref = useRef<HTMLSpanElement | null>(null);
  const last = useRef(value);
  useEffect(() => {
    const el = ref.current;
    if (!el) return;
    if (!el.textContent) el.textContent = String(last.current);
    const from = last.current;
    last.current = value;
    if (from === value || window.matchMedia('(prefers-reduced-motion: reduce)').matches) { el.textContent = String(value); return; }
    // 0.5 s, cubic ease-out; one rAF loop per change, cancelled on the next.
    const t0 = performance.now();
    let raf = requestAnimationFrame(function step(now) {
      const k = Math.min(1, (now - t0) / 500);
      el.textContent = String(Math.round(from + (value - from) * (1 - (1 - k) ** 3)));
      if (k < 1) raf = requestAnimationFrame(step);
    });
    return () => { cancelAnimationFrame(raf); el.textContent = String(value); };
  }, [value]);
  return ref;
}

export default function Planner({ t }: { t: Copy }) {
  const L = t.planner;
  const A = L.app;
  const [budget, setBudget] = useState(60);
  const [contact, setContact] = useState(true);
  const [approved, setApproved] = useState(false);
  const r = useMemo(() => plan({ gaps: demoGaps, actions: demoActions, budget, allowContact: contact }), [budget, contact]);
  const budgetId = useId();
  const root = useRef<HTMLElement | null>(null);
  useEffect(() => setApproved(false), [r]);
  // once the reader works in the window, its scroll-driven tilt stops (nothing clickable moves)
  useEffect(() => {
    const el = root.current;
    if (!el) return;
    const on = (e: Event) => { if ((e.target as HTMLElement).closest('.app')) el.classList.add('is-engaged'); };
    el.addEventListener('pointerdown', on);
    el.addEventListener('focusin', on);
    return () => { el.removeEventListener('pointerdown', on); el.removeEventListener('focusin', on); };
  }, []);

  // One entry sequence when the window comes into view: the frame, then the rows, then the totals.
  useMotion((m) => {
    const { gsap, ScrollTrigger, MQ } = m;
    const el = root.current;
    if (!el) return;
    const mm = gsap.matchMedia();
    mm.add(MQ.motion, () => {
      const q = (s: string) => Array.from(el.querySelectorAll(s));
      const tl = gsap.timeline({ paused: true, defaults: { ease: 'power3.out' } });
      tl.fromTo(q('.app'), { opacity: 0, y: 40, scale: 0.97 }, { opacity: 1, y: 0, scale: 1, duration: 0.7 }, 0)
        .fromTo(q('.app__nav li'), { opacity: 0, x: -12 }, { opacity: 1, x: 0, duration: 0.35, stagger: 0.05 }, 0.3)
        .fromTo(q('.lab-gap'), { opacity: 0, y: 10 }, { opacity: 1, y: 0, duration: 0.35, stagger: 0.05 }, 0.45)
        .fromTo(q('.lab-act'), { opacity: 0, y: 10 }, { opacity: 1, y: 0, duration: 0.35, stagger: 0.05 }, 0.6)
        .fromTo(q('.app__foot'), { opacity: 0, y: 12 }, { opacity: 1, y: 0, duration: 0.45 }, 0.9);
      const st = ScrollTrigger.create({ trigger: el.querySelector('.app')!, start: 'top 75%', once: true, onEnter: () => tl.play() });
      return () => st.kill();
    });
    return () => mm.revert();
  }, [], true);

  const selected = new Set(r.selected);
  const covered = new Set(r.covered);
  const coverBy = (g: string) => demoActions.filter((a) => selected.has(a.id) && a.covers.includes(g)).map((a) => L.short[a.id]).join(', ');
  const used = r.minutes, free = Math.max(0, budget - used);
  const nCov = useCount(r.covered.length), nMin = useCount(used), nFree = useCount(free);
  const active = SCENARIOS.find((s) => s.budget === budget && s.contact === contact)?.id;

  return (
    <section id="planner" className="planner-sec cover cover--down" ref={root} aria-labelledby="planner-title">
      <div className="wrap">
        <div className="lab-head">
          <SplitTitle id="planner-title" text={L.title} />
          <p className="lead">{L.lead}</p>
        </div>

        <div className="app">
          <div className="app__bar" aria-hidden="true">
            <span className="app__dots"><i /><i /><i /></span>
            <span className="app__title mono">{A.window}</span>
          </div>
          <div className="app__body">
            <aside className="app__nav" aria-hidden="true">
              <p className="app__brand"><Wordmark shadeId="appAfiShade" blink={false} /></p>
              <ul>
                {A.nav.map((n, i) => { const Icon = NAV_ICONS[i]!; return <li key={n} className={i === 3 ? 'is-on' : ''}><Icon size={16} strokeWidth={1.8} /> {n}</li>; })}
              </ul>
              <p className="app__user"><span className="ru-av ru-av--MK">{A.user}</span></p>
            </aside>

            <div className="app__main">
              <div className="app__head">
                <div>
                  <p className="app__crumb mono">{A.crumb}</p>
                  <h3 className="app__h">{A.heading} <span className="app__draft mono">{A.draft}</span></h3>
                </div>
                <div className="lab__scen" role="group" aria-label={L.scenarios}>
                  {SCENARIOS.map((s) => (
                    <button key={s.id} type="button" className={`scen${active === s.id ? ' is-on' : ''}`} aria-pressed={active === s.id} onClick={() => { setBudget(s.budget); setContact(s.contact); }}>
                      {L.scenario[s.id]}
                    </button>
                  ))}
                </div>
              </div>

              <div className="app__tools">
                <div className="lab__field">
                  <label htmlFor={budgetId}>{L.budget} <strong className="mono">{L.minutes(budget)}</strong></label>
                  <input id={budgetId} type="range" min={0} max={MAX} step={5} value={budget} onChange={(e) => setBudget(Number(e.target.value))} style={{ '--fill': `${(budget / MAX) * 100}%` } as React.CSSProperties} />
                </div>
                <label className="toggle">
                  <input type="checkbox" checked={contact} onChange={(e) => setContact(e.target.checked)} />
                  <span className="toggle__track" aria-hidden="true" />
                  {L.contact}
                </label>
              </div>

              <div className="app__cols">
                <div className="app__panel">
                  <p className="app__ph mono">{L.gapsTitle} <b>{demoGaps.length}</b></p>
                  <ul className="lab__gaps" aria-label={L.gapsTitle}>
                    {demoGaps.map((g) => {
                      const c = covered.has(g.id);
                      return (
                        <li key={g.id} className={`lab-gap${c ? ' is-planned' : ' is-open'}`}>
                          <span className="lab-gap__dot" aria-hidden="true" />
                          <span className="lab-gap__name">{L.gapNames[g.id]}</span>
                          <span className="lab-gap__meta mono">{c ? `${L.planned}: ${coverBy(g.id)}` : L.outside}</span>
                        </li>
                      );
                    })}
                  </ul>
                </div>
                <div className="app__panel">
                  <p className="app__ph mono">{L.actionsTitle} <b>{demoActions.length}</b></p>
                  <ul className="lab__acts" aria-label={L.actionsTitle}>
                    {demoActions.map((a) => {
                      const on = selected.has(a.id), off = a.needsContact && !contact;
                      return (
                        <li key={a.id} className={`lab-act${on ? ' is-on' : ''}${off ? ' is-off' : ''}`}>
                          <span className="lab-act__mark" aria-hidden="true"><svg viewBox="0 0 16 16" width="12" height="12"><path d="m3.5 8.4 3 3 6-6.6" /></svg></span>
                          <span className="lab-act__name">{L.actions[a.id]}</span>
                          <span className="lab-act__meta mono">{L.minutes(a.minutes)} · {L.covers(a.covers.length)}{a.needsContact ? ` · ${L.needsContact}` : ''}</span>
                          <span className="sr-only">{off ? L.excluded : on ? L.chosen : L.notChosen}</span>
                        </li>
                      );
                    })}
                  </ul>
                </div>
              </div>

              <div className="app__foot">
                <div className="lab__meter" aria-hidden="true">
                  <div className="lab__bar">
                    {demoActions.filter((a) => selected.has(a.id)).map((a) => (
                      <i key={a.id} style={{ width: `${(a.minutes / MAX) * 100}%` }}><span className="mono">{L.short[a.id]}</span></i>
                    ))}
                    <b style={{ width: `${(free / MAX) * 100}%` }} />
                  </div>
                  <span className="lab__cap" style={{ left: `${(budget / MAX) * 100}%` }} />
                </div>
                <dl className="lab__kpis" aria-live="polite">
                  <div><dt>{L.gaps}</dt><dd className="mono"><span ref={nCov} /><small>/{demoGaps.length}</small></dd></div>
                  <div><dt>{L.cost}</dt><dd className="mono"><span ref={nMin} /><small> min</small></dd></div>
                  <div><dt>{L.unused}</dt><dd className="mono"><span ref={nFree} /><small> min</small></dd></div>
                </dl>
                <div className="app__approve">
                  <button type="button" className="btn btn--primary" onClick={() => setApproved(true)} disabled={r.selected.length === 0}>{A.approve}</button>
                  <p className="app__ok" role="status">{approved ? A.approved(r.selected.length) : ''}</p>
                </div>
              </div>
            </div>
          </div>
        </div>
        <p className="lab__note">{L.notProof}</p>
        <p className="fineprint">{L.disclaimer}</p>
        <p className="planner-cta"><a className="btn btn--line btn--lg" href={INSTALL_URL}>{L.cta} <span aria-hidden="true">→</span></a></p>
      </div>
    </section>
  );
}
