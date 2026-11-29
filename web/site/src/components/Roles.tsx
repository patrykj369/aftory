// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// One product view, four perspectives. The same six panels (release, vulnerability
// assessment, impact, deployments, campaign, report) re-arrange themselves for
// DevOps, Security, Support and Management: the panel that answers that role's
// question grows and shows its details, the rest step back. Positions animate
// with GSAP Flip (loaded on the first switch); without motion they just change.
// Contents are demo data and only concepts the product actually has (docs/03).
import { useLayoutEffect, useRef, useState } from 'react';
import type { Copy } from '../i18n';
import { loadMotion, type Motion } from '../motion/useMotion';
import { StatusIcon } from './Status';
import SplitTitle from './SplitTitle';

type Size = 'lg' | 'md' | 'sm';
type Tile = 'release' | 'vuln' | 'impact' | 'deploy' | 'campaign' | 'report';
const LAYOUT: Record<string, [Tile, Size][]> = {
  security: [['vuln', 'lg'], ['impact', 'md'], ['release', 'md'], ['report', 'md'], ['deploy', 'sm'], ['campaign', 'sm']],
  devops: [['release', 'lg'], ['deploy', 'md'], ['impact', 'md'], ['vuln', 'md'], ['campaign', 'sm'], ['report', 'sm']],
  support: [['campaign', 'lg'], ['impact', 'md'], ['report', 'md'], ['deploy', 'md'], ['vuln', 'sm'], ['release', 'sm']],
  management: [['report', 'lg'], ['impact', 'md'], ['campaign', 'md'], ['vuln', 'md'], ['release', 'sm'], ['deploy', 'sm']],
};
const ROLES = Object.keys(LAYOUT);
const IMPACT: [string, string][] = [['affected', 'C'], ['unknown', 'B'], ['fixed', 'A'], ['fixed', 'D']];

// Flip is only needed once someone switches a role, so it loads then (with the motion module).
let flipLoad: Promise<{ m: Motion; Flip: typeof Flip }> | null = null;
const loadFlip = () => (flipLoad ??= Promise.all([loadMotion(), import('gsap/Flip')]).then(([m, f]) => { m.gsap.registerPlugin(f.Flip); return { m, Flip: f.Flip }; }));

export default function Roles({ t }: { t: Copy }) {
  const R = t.roles;
  const [role, setRole] = useState(0);
  const grid = useRef<HTMLDivElement | null>(null);
  const pending = useRef<{ state: Flip.FlipState; Flip: typeof Flip; m: Motion } | null>(null);
  const reduced = () => window.matchMedia('(prefers-reduced-motion: reduce)').matches;

  const pick = async (i: number) => {
    if (i === role) return;
    if (!reduced() && grid.current) {
      const { m, Flip: F } = await loadFlip();
      pending.current = { state: F.getState(grid.current.querySelectorAll('.rt')), Flip: F, m };
    }
    setRole(i);
  };

  useLayoutEffect(() => {
    const p = pending.current;
    if (!p || !grid.current) return;
    pending.current = null;
    const { gsap, EASE } = p.m;
    p.Flip.from(p.state, { duration: 0.7, ease: EASE.inOut, stagger: 0.025, nested: true, scale: false, zIndex: 2 });
    gsap.fromTo(grid.current.querySelectorAll('.rt--lg .rt__more li'), { opacity: 0, y: 8 }, { opacity: 1, y: 0, duration: 0.35, stagger: 0.06, delay: 0.35 });
    gsap.fromTo('.roles__q', { opacity: 0, y: 14 }, { opacity: 1, y: 0, duration: 0.45, ease: EASE.out });
  }, [role]);

  const key = ROLES[role]!;
  const card = R.cards[role]!;
  return (
    <section id="roles" className="roles-sec" aria-labelledby="roles-title">
      <div className="wrap">
        <div className="roles-head">
          <SplitTitle id="roles-title" text={R.title} />
          <div className="roles-tabs" role="tablist" aria-label={R.label}>
            {R.cards.map((c, i) => (
              <button key={c.role} type="button" role="tab" id={`role-tab-${i}`} aria-selected={role === i} aria-controls="role-panel" className={`roles-tab${role === i ? ' is-on' : ''}`} onClick={() => pick(i)}
                onKeyDown={(e) => { if (e.key === 'ArrowRight' || e.key === 'ArrowLeft') { const n = (i + (e.key === 'ArrowRight' ? 1 : 3)) % 4; pick(n); (e.currentTarget.parentElement!.children[n] as HTMLElement).focus(); } }}
                tabIndex={role === i ? 0 : -1}>
                {c.role}
              </button>
            ))}
          </div>
        </div>
        <div className="roles-view" id="role-panel" role="tabpanel" aria-labelledby={`role-tab-${role}`}>
          <div className="roles__qa">
            <p className="roles__q">“{card.q}”</p>
            <p className="roles__a">{card.a}</p>
          </div>
          <div className="roles__grid" ref={grid} data-role={key}>
            {LAYOUT[key]!.map(([id, size]) => {
              const tile = R.tiles[id]!;
              return (
                <article key={id} data-flip-id={id} className={`rt rt--${size} rt--${id}`}>
                  <p className="rt__t mono">{tile.t}</p>
                  <p className="rt__v">{tile.v}</p>
                  {id === 'impact' && (
                    <ul className="rt__impact">{IMPACT.map(([s, c], i) => <li key={i} className={`status--${s}`}><StatusIcon state={s as never} /> <span>{R.customer} {c}</span> <em>{t.states[s as 'fixed']}</em></li>)}</ul>
                  )}
                  <ul className="rt__more">{tile.d.map((d) => <li key={d}>{d}</li>)}</ul>
                </article>
              );
            })}
          </div>
          <p className="roles__demo mono">{t.days.demo}</p>
        </div>
      </div>
    </section>
  );
}
