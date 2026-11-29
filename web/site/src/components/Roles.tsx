// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Four people, four questions, one product. Each role gets its own card with a
// small piece of the real interface that answers its question: an approved
// assessment with its impact list (Product Security), the release chain kept
// apart from runtime proof (DevOps), a campaign log (Support) and a report
// snapshot (Management). Each piece plays in order when the card comes into
// view (CSS transitions on [data-reveal]): the impact list is assessed row by
// row, the pipeline runs step by step, the log fills message by message, the
// report is built cell by cell. Pointing at a card or clicking it plays it
// again. With reduced motion everything is simply there. Only concepts the
// product has (docs/03).
import { useEffect, useRef } from 'react';
import { BriefcaseBusiness, GitBranch, Headset, ShieldCheck, type LucideIcon } from 'lucide-react';
import type { Copy } from '../i18n';
import type { NodeState } from '../demo/ledger';
import { StatusIcon } from './Status';
import SplitTitle from './SplitTitle';

const ICONS: LucideIcon[] = [ShieldCheck, GitBranch, Headset, BriefcaseBusiness];
const KEYS = ['sec', 'ops', 'sup', 'mgmt'] as const;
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

/** Play a card's sequence again: snap the pieces back without transitions, then let them run. */
function replay(card: HTMLElement, force: boolean) {
  if (!card.classList.contains('is-play') || window.matchMedia('(prefers-reduced-motion: reduce)').matches) return;
  const now = performance.now();
  const last = Number(card.dataset.played || 0);
  if (!force && now - last < 3200) return;
  card.dataset.played = String(now);
  card.classList.add('is-reset', 'is-replay');
  card.classList.remove('is-play');
  void card.offsetWidth;
  card.classList.remove('is-reset');
  card.classList.add('is-play');
}

export default function Roles({ t }: { t: Copy }) {
  const R = t.roles;
  const grid = useRef<HTMLDivElement | null>(null);
  // Each card plays its sequence once when most of it is on screen.
  useEffect(() => {
    const cards = Array.from(grid.current?.querySelectorAll<HTMLElement>('.rc') ?? []);
    if (!('IntersectionObserver' in window)) { cards.forEach((c) => c.classList.add('is-play')); return; }
    const io = new IntersectionObserver((es) => es.forEach((e) => {
      if (e.isIntersecting) { e.target.classList.add('is-play'); (e.target as HTMLElement).dataset.played = String(performance.now()); io.unobserve(e.target); }
    }), { threshold: 0.45 });
    cards.forEach((c) => io.observe(c));
    return () => io.disconnect();
  }, []);
  return (
    <section id="roles" className="roles-sec" aria-labelledby="roles-title">
      <div className="wrap">
        <div className="roles-head">
          <SplitTitle id="roles-title" text={R.title} />
          <div className="roles-avs" aria-hidden="true">
            {ICONS.map((Icon, i) => <span key={i} className={`roles-av roles-av--${KEYS[i]}`}><Icon size={18} strokeWidth={1.8} /></span>)}
          </div>
        </div>
        <div className="roles-grid" ref={grid}>
          {R.cards.map((c, i) => {
            const Icon = ICONS[i]!;
            const View = UI[i]!;
            return (
              <article
                key={c.role}
                className={`rc rc--${KEYS[i]}`}
                data-reveal
                style={{ ['--d' as string]: `${(i % 2) * 120}ms` }}
                onPointerEnter={(e) => { if (e.pointerType === 'mouse') replay(e.currentTarget, false); }}
                onClick={(e) => replay(e.currentTarget, true)}
              >
                <header className="rc__head">
                  <span className={`roles-av roles-av--${KEYS[i]}`} aria-hidden="true"><Icon size={18} strokeWidth={1.8} /></span>
                  <div>
                    <h3 className="rc__role">{c.role}</h3>
                    <p className="rc__q">“{c.q}”</p>
                  </div>
                </header>
                <View t={t} />
                <p className="rc__a">{c.a}</p>
              </article>
            );
          })}
        </div>
      </div>
    </section>
  );
}
