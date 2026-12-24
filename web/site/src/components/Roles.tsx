// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Four people, four questions, one product: a single product window whose
// view switches with the role (tabs). Product Security sees an approved
// assessment with its impact list, DevOps the release chain kept apart from
// runtime proof, Support a campaign log, Management a report snapshot. The
// switch takes 400-700 ms (a mask, not a fade-and-slide); then the view plays
// its short sequence (CSS transitions). With reduced motion everything is
// simply there. Only concepts the product has (docs/03).
import { useEffect, useRef, useState } from 'react';
import { BriefcaseBusiness, GitBranch, Headset, ShieldCheck, type LucideIcon } from 'lucide-react';
import type { Copy } from '../i18n';
import type { NodeState } from '../demo/ledger';
import { StatusIcon } from './Status';
import SplitTitle from './SplitTitle';

const ICONS: LucideIcon[] = [ShieldCheck, GitBranch, Headset, BriefcaseBusiness];
const IMPACT: [NodeState, string][] = [['affected', 'C'], ['unknown', 'B'], ['fixed', 'A'], ['fixed', 'D']];

function Security({ t }: { t: Copy }) {
  const u = t.roles.ui.sec;
  return (
    <div className="ru ru-sec" aria-hidden="true">
      <div className="ru-sec__head">
        <span className="ru-sec__cve mono">{u.cve}</span>
        <span className="ru-pill"><StatusIcon state="fixed" size={12} /> {u.badge}</span>
      </div>
      <p className="ru-sec__scope">{u.scope}</p>
      <ul className="ru-sec__list">
        {IMPACT.map(([s, c], i) => (
          <li key={c} className={`ru-step status--${s}`} style={{ ['--i' as string]: i }}>
            <StatusIcon state={s} size={14} /> <span>{t.roles.customer} {c}</span> <em>{t.states[s]}</em>
          </li>
        ))}
      </ul>
      <p className="ru-sec__foot mono"><span>{u.source}</span><b className="status--unknown">{u.count}</b></p>
    </div>
  );
}

function Ops({ t }: { t: Copy }) {
  const u = t.roles.ui.ops;
  return (
    <div className="ru ru-ops" aria-hidden="true">
      <ol className="ru-ops__chain">
        {u.steps.map(([k, v], i) => (
          <li key={k} className="ru-step ru-ops__node" style={{ ['--i' as string]: i }}><span className="mono">{k}</span><b>{v}</b></li>
        ))}
        <i className="ru-ops__pkt" />
      </ol>
      <div className="ru-ops__proof ru-step" style={{ ['--i' as string]: 4 }}>
        <span className="mono">{u.proof}</span>
        <span className="ru-ops__dots">{[0, 1, 2, 3].map((n) => <i key={n} className={n === 0 ? 'on' : ''} />)}</span>
        <b>{u.proofV}</b>
      </div>
      <p className="ru-ops__note">{u.note}</p>
    </div>
  );
}

function Support({ t }: { t: Copy }) {
  const u = t.roles.ui.sup;
  return (
    <div className="ru ru-sup" aria-hidden="true">
      <div className="ru-sup__head">
        <b>{u.title}</b>
        <span className="mono">{u.progress}</span>
        <i className="ru-sup__bar"><b /></i>
      </div>
      <ul className="ru-sup__log">
        {u.log.map(([who, msg, time], i) => (
          <li key={i} className="ru-step" style={{ ['--i' as string]: i }}>
            <span className={`ru-av ru-av--${who}`}>{who}</span>
            <p>{msg}</p>
            <time className="mono">{time}</time>
          </li>
        ))}
        <li className="ru-step ru-sup__typing" style={{ ['--i' as string]: 3 }}>
          <span className="ru-av ru-av--AN">AN</span>
          <p><i /><i /><i /></p>
        </li>
      </ul>
      <p className="ru-sup__task mono"><StatusIcon state="pending" size={12} /> {u.task}</p>
    </div>
  );
}

function Mgmt({ t }: { t: Copy }) {
  const u = t.roles.ui.mgmt;
  return (
    <div className="ru ru-mgmt" aria-hidden="true">
      <div className="ru-mgmt__head"><b>{u.title}</b><span className="mono">{u.time}</span></div>
      <p className="ru-mgmt__scope mono">{u.scope}</p>
      <ul className="ru-mgmt__rows">
        {u.rows.map(([c, states], i) => (
          <li key={c} className="ru-step" style={{ ['--i' as string]: i }}>
            <span>{t.roles.customer} {c}</span>
            <span className="ru-mgmt__cells">{states.split(' ').map((s, n) => <i key={n} className={`ru-cell ru-cell--${s}`} style={{ ['--n' as string]: n }} />)}</span>
          </li>
        ))}
      </ul>
      <p className="ru-mgmt__foot"><span><StatusIcon state="fixed" size={12} /> {u.ids}</span><span><StatusIcon state="stale" size={12} /> {u.exception}</span></p>
    </div>
  );
}

const UI = [Security, Ops, Support, Mgmt];
const NAV_FOR = [2, 0, 3, 5]; // which part of the product each role works in

/** One product window; the role tabs switch what it shows (400-700 ms), never four separate dashboards. */
export default function Roles({ t }: { t: Copy }) {
  const R = t.roles;
  const A = t.planner.app;
  const [r, setR] = useState(0);
  const pane = useRef<HTMLDivElement | null>(null);
  const tabs = useRef<(HTMLButtonElement | null)[]>([]);
  // replay the pane's sequence when the role changes or the window first comes into view
  useEffect(() => {
    const el = pane.current;
    if (!el) return;
    el.classList.remove('is-play');
    void el.offsetWidth;
    if (!('IntersectionObserver' in window)) { el.classList.add('is-play'); return; }
    const io = new IntersectionObserver(([e]) => { if (e?.isIntersecting) { el.classList.add('is-play'); io.disconnect(); } }, { threshold: 0.35 });
    io.observe(el);
    return () => io.disconnect();
  }, [r]);
  const onKey = (e: React.KeyboardEvent) => {
    const d = e.key === 'ArrowDown' || e.key === 'ArrowRight' ? 1 : e.key === 'ArrowUp' || e.key === 'ArrowLeft' ? -1 : 0;
    if (!d) return;
    e.preventDefault();
    const n = (r + d + R.cards.length) % R.cards.length;
    setR(n);
    tabs.current[n]?.focus();
  };
  const View = UI[r]!;
  const c = R.cards[r]!;
  return (
    <section id="roles" className="roles3 cover" aria-labelledby="roles-title">
      <div className="wrap roles3__grid">
        <div className="roles3__side">
          <SplitTitle id="roles-title" text={R.title} />
          <div className="roles3__tabs" role="tablist" aria-orientation="vertical" onKeyDown={onKey}>
            {R.cards.map((card, i) => {
              const Icon = ICONS[i]!;
              return (
                <button key={card.role} ref={(b) => { tabs.current[i] = b; }} type="button" role="tab" id={`role-tab-${i}`} aria-controls="role-pane"
                  aria-selected={r === i} tabIndex={r === i ? 0 : -1} className={`roles3__tab${r === i ? ' is-on' : ''}`} onClick={() => setR(i)}>
                  <Icon size={18} strokeWidth={1.8} aria-hidden="true" />
                  <span><b>{card.role}</b><em>“{card.q}”</em></span>
                </button>
              );
            })}
          </div>
        </div>
        <div className="roles3__win">
          <div className="app roles3__app">
            <div className="app__bar" aria-hidden="true">
              <span className="app__dots"><i /><i /><i /></span>
              <span className="app__title mono">Aftory · {A.nav[NAV_FOR[r]!]}</span>
            </div>
            <div className="roles3__body">
              <ul className="roles3__nav" aria-hidden="true">
                {A.nav.map((n, i) => <li key={n} className={i === NAV_FOR[r] ? 'is-on' : ''}>{n}</li>)}
              </ul>
              <div className="roles3__pane" id="role-pane" role="tabpanel" aria-labelledby={`role-tab-${r}`} ref={pane} key={r}>
                <View t={t} />
              </div>
            </div>
          </div>
          <p className="roles3__a" aria-live="polite">{c.a}</p>
        </div>
      </div>
    </section>
  );
}
